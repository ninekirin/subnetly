using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;

namespace Subnetly.Tests;

public class ExportTests : IDisposable
{
    readonly DirectoryInfo dir = Directory.CreateTempSubdirectory();
    readonly Entry row = new(0xC0A80102, State.Assigned, "=1+2", "001122334455", "測試, \"Lab\"\nA&B");
    public void Dispose() => dir.Delete(true);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(300)]
    public void WorkbookValidatesAndPreservesText(int count)
    {
        string path = Path.Combine(dir.FullName, "data.xlsx");
        AddressExport.Save(path, Enumerable.Repeat(row, count), true);
        using var file = SpreadsheetDocument.Open(path, false);
        Assert.Empty(new OpenXmlValidator().Validate(file).Select(e => e.Description));
        var sheet = file.WorkbookPart!.WorksheetParts.Single().Worksheet;
        var rows = sheet.Descendants<Row>().ToArray();
        Assert.Equal(count + 1, rows.Length);
        Assert.Equal($"A1:E{count + 1}", sheet.GetFirstChild<AutoFilter>()!.Reference!.Value);
        Assert.Empty(sheet.Descendants<CellFormula>());
        if (count > 0)
            Assert.Equal(new[] { "192.168.1.2", row.Host, row.Mac, Texts.T("Assigned"), row.Description },
                rows.Last().Elements<Cell>().Select(c => c.InnerText));
    }

    [Fact]
    public void CsvCanBeReimported()
    {
        string path = Path.Combine(dir.FullName, "data.csv");
        AddressExport.Save(path, [row], false);
        using var reader = File.OpenText(path);
        Assert.Equal(row, Assert.Single(Csv.Read(reader)));
    }

    [Fact]
    public void FailedExportKeepsPreviousFile()
    {
        string path = Path.Combine(dir.FullName, "data.xlsx");
        File.WriteAllText(path, "original");
        Assert.Throws<InvalidDataException>(() => AddressExport.Save(path, [row with { Description = new string('a', 32768) }], true));
        Assert.Equal("original", File.ReadAllText(path));
        Assert.Single(dir.GetFiles());
    }
}
