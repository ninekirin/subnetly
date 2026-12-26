using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;

namespace Subnetly.Tests;

public class ExportTests : IDisposable
{
    readonly DirectoryInfo dir = Directory.CreateTempSubdirectory();
    readonly Entry row = new(0xC0A80102, State.Assigned, "=1+2", "00:11:22:33:44:55", "測試, \"Lab\"\nA&B");
    public void Dispose() => dir.Delete(true);

    Store Create(int count)
    {
        var db = new Store(Path.Combine(dir.FullName, "test.db"), true);
        db.Save(new(0, "group", "name", new("192.168.0.0/16")));
        db.Define(new("type", ["AP", "PC"]));
        db.Import(db.Subnets()[0], Enumerable.Range(0, count).Select(i => row with { Address = row.Address + i }));
        return db;
    }

    [Fact]
    public void SheetNamesAreUniqueAndMetadataHidden()
    {
        using var db = Create(1);
        db.Save(new(0, "B", "name", new("10.0.0.0/24")));
        var path = Path.Combine(dir.FullName, "names.xlsx");
        AddressExport.Save(path, db, titleKey: "Name");
        using var file = SpreadsheetDocument.Open(path, false);
        var book = file.WorkbookPart!;
        Assert.Equal(new[] { "name", "name (2)" }, book.Workbook.Descendants<Sheet>().Take(2).Select(x => x.Name!.Value));
        Assert.All(book.WorksheetParts, p => Assert.True(p.Worksheet.Descendants<Row>().First().Hidden!.Value));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(300)]
    public void WorkbookValidatesAndPreservesText(int count)
    {
        string path = Path.Combine(dir.FullName, "data.xlsx");
        using var db = Create(count); AddressExport.Save(path, db);
        using var file = SpreadsheetDocument.Open(path, false);
        Assert.Empty(new OpenXmlValidator().Validate(file).Select(e => e.Description));
        Assert.Equal(2, file.WorkbookPart!.WorksheetParts.Count());
        var sheet = file.WorkbookPart!.WorksheetParts.Single(p => p.Worksheet.GetFirstChild<AutoFilter>() != null).Worksheet;
        var rows = sheet.Descendants<Row>().ToArray();
        Assert.Equal(count + 2, rows.Length);
        Assert.Equal($"A2:G{count + 2}", sheet.GetFirstChild<AutoFilter>()!.Reference!.Value);
        Assert.Empty(sheet.Descendants<CellFormula>());
        if (count > 0)
            Assert.Equal(new[] { "192.168.1.2", row.Host, row.Mac, Texts.T("Assigned"), row.Description, "", "" },
                rows[2].Elements<Cell>().Select(c => c.InnerText));
    }

    [Fact]
    public void CsvCanBeReimported()
    {
        string path = Path.Combine(dir.FullName, "data.csv");
        using var db = Create(1); AddressExport.Save(path, db, db.Subnets()[0]);
        using var reader = File.OpenText(path);
        Assert.Equal(row, Assert.Single(Csv.Read(reader)));
    }

    [Fact]
    public void FailedExportKeepsPreviousFile()
    {
        string path = Path.Combine(dir.FullName, "data.xlsx");
        File.WriteAllText(path, "original");
        using var db = Create(1);
        db.Save(db.Subnets()[0], row with { Description = new string('a', 32768) });
        Assert.Throws<ExcelLimitException>(() => AddressExport.Save(path, db));
        Assert.Equal("original", File.ReadAllText(path));
        Assert.Equal(2, dir.GetFiles().Length);
    }
}

public class ExternalSheetTests
{
    [Fact]
    public void EquipmentIpUsesMostFrequentNonemptyNameAndSkipsPlaceholders()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "devices.xlsx");
            using (var file = SpreadsheetDocument.Create(path, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook))
            {
                var book = file.AddWorkbookPart();
                var sheet = book.AddNewPart<WorksheetPart>();
                var data = new SheetData();
                sheet.Worksheet = new Worksheet(data);
                book.Workbook = new Workbook(new Sheets(new Sheet { Name = "Test", SheetId = 1U, Id = book.GetIdOfPart(sheet) }));
                foreach (var (ip, name) in new[] { ("Equipment IP", "Network Switch"), ("10.1.2.1", "A"), ("10.1.2.2", "B"), ("10.1.2.3", "B"), ("10.1.2.xx", "C") })
                {
                    data.Append(new Row(new[] { ip, name }.Select(s => new Cell(new InlineString(new Text(s))) { DataType = CellValues.InlineString })));
                }
            }
            var plan = WorkbookImport.Read(path, nameColumn: "Network Switch");
            Assert.Equal(3, plan.Count);
            Assert.Equal(1, plan.Skipped);
            Assert.Equal("B", Assert.Single(plan.Blocks).Subnet.Name);
            Assert.Equal("Test", plan.Blocks.Single().Subnet.Folder);
            var grouped = WorkbookImport.Read(path, nameColumn: "Equipment IP", groupColumn: "Network Switch");
            Assert.Equal(2, grouped.Blocks.Count());
            Assert.Equal(2, grouped.Blocks.Single(b => b.Subnet.Folder == "B").Entries.Count);
            Assert.Equal("10.1.2.1", grouped.Blocks.Single(b => b.Subnet.Folder == "A").Subnet.Name);
            grouped.Create(path + ".subnetly");
            using var imported = new Store(path + ".subnetly");
            Assert.Equal(new[] { "A", "B" }, imported.Subnets().Select(s => s.Folder));
        }
        finally { dir.Delete(true); }
    }
}
