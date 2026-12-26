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
    public void SingleSheetHasOnlySelectedColumnsAndNoHiddenRows()
    {
        using var db = Create(1);
        db.Save(new(0, "B", "name", new("192.168.0.0/16")));
        db.Save(db.Subnets().Single(s => s.Folder == "B"), row with { Extra = Entry.Pack(new() { ["type"] = "PC" }) });
        var path = Path.Combine(dir.FullName, "report.xlsx");
        AddressExport.Save(path, db, options: new(ExcelLayout.Single, ["Group", "IP", "@type"], "Lab/IT"));
        using var file = SpreadsheetDocument.Open(path, false);
        Assert.Empty(new OpenXmlValidator().Validate(file));
        Assert.Equal("Lab-IT", Assert.Single(file.WorkbookPart!.Workbook.Descendants<Sheet>()).Name!.Value);
        var sheet = Assert.Single(file.WorkbookPart.WorksheetParts).Worksheet;
        Assert.Equal("A1:C3", sheet.GetFirstChild<AutoFilter>()!.Reference!.Value);
        var rows = sheet.Descendants<Row>().ToArray();
        Assert.All(rows, r => Assert.False(r.Hidden!.Value));
        Assert.Equal(new[] { Texts.T("Group"), Texts.T("IP"), "type" }, rows[0].Elements<Cell>().Select(c => c.InnerText));
        Assert.Contains(rows, r => r.Elements<Cell>().Select(c => c.InnerText).SequenceEqual(["B", row.IP, "PC"]));
    }

    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 3)]
    public void GroupByRowAcrossSubnetsKeepsEveryRecord(bool normalize, int count)
    {
        using var db = Create(0);
        var first = db.Subnets().Single();
        string[] labels = ["安远分行营业部", "安远分行营业部（1）", "安远分行营业部 (2)", "Other", ""];
        db.Import(first, labels.Select((label, i) => row with { Address = row.Address + i, Extra = Entry.Pack(new() { ["type"] = label }) }));
        db.Save(new(0, "B", "name", new("192.168.0.0/16")));
        db.Save(db.Subnets().Single(s => s.Folder == "B"), row with { Extra = Entry.Pack(new() { ["type"] = labels[0] }) });
        var path = Path.Combine(dir.FullName, "groups.xlsx");
        AddressExport.Save(path, db, titleKey: "@type", options: new(ExcelLayout.ByValue, ["IP", "@type"], IgnoreSuffix: normalize));
        using var file = SpreadsheetDocument.Open(path, false);
        Assert.Empty(new OpenXmlValidator().Validate(file));
        var book = file.WorkbookPart!;
        var sheets = book.Workbook.Descendants<Sheet>().ToArray();
        Assert.Equal(count, sheets.Length);
        Assert.Contains(sheets, s => s.Name == Texts.T("NoSheetValue"));
        var branch = sheets.Single(s => s.Name == labels[0]);
        var part = (WorksheetPart)book.GetPartById(branch.Id!);
        Assert.Equal(normalize ? 4 : 2, part.Worksheet.Descendants<Row>().Count() - 1);
        Assert.Equal(6, book.WorksheetParts.Sum(p => p.Worksheet.Descendants<Row>().Count() - 1));
        Assert.Contains(book.WorksheetParts.SelectMany(p => p.Worksheet.Descendants<Cell>()), c => c.InnerText == labels[1]);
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
