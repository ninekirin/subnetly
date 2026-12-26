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
