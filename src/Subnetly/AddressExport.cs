using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using static Subnetly.Texts;

namespace Subnetly;

public sealed class ExcelLimitException : Exception;

public static class AddressExport
{
    public static void Save(string path, IEnumerable<Entry> entries, bool excel)
    {
        if (!path.EndsWith(excel ? ".xlsx" : ".csv", StringComparison.OrdinalIgnoreCase))
            throw new FormatException();

        // Keep the original file intact until the new document is fully written.
        var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
        try
        {
            using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.ReadWrite))
            {
                if (excel) WriteWorkbook(stream, entries);
                else
                {
                    using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(true));
                    Csv.Write(writer, entries);
                }
            }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private static void WriteWorkbook(Stream stream, IEnumerable<Entry> entries)
    {
        using var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook);
        var book = document.AddWorkbookPart();
        var sheet = book.AddNewPart<WorksheetPart>();
        book.Workbook = new Workbook(new Sheets(new Sheet
        {
            SheetId = 1U,
            Id = book.GetIdOfPart(sheet),
            Name = T("IP")
        }));
        book.AddNewPart<WorkbookStylesPart>().Stylesheet = new Stylesheet(
            new Fonts(new Font(), new Font(new Bold(), new Color { Rgb = "FFFFFFFF" })),
            new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }),
                new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
                new Fill(new PatternFill(new ForegroundColor { Rgb = "FF334B86" }) { PatternType = PatternValues.Solid })),
            new Borders(new Border()),
            new CellStyleFormats(new CellFormat()),
            new CellFormats(new CellFormat(), new CellFormat { FontId = 1U, FillId = 2U, ApplyFont = true, ApplyFill = true }));

        using var writer = OpenXmlWriter.Create(sheet);
        writer.WriteStartElement(new Worksheet());
        writer.WriteElement(new SheetViews(new SheetView(new Pane
        {
            VerticalSplit = 1D,
            TopLeftCell = "A2",
            ActivePane = PaneValues.BottomLeft,
            State = PaneStateValues.Frozen
        })
        { WorkbookViewId = 0U }));
        var columns = new Columns();
        double[] widths = [19, 28, 23, 16, 55];
        for (uint i = 1; i <= widths.Length; i++)
            columns.Append(new Column { Min = i, Max = i, CustomWidth = true, Width = widths[i - 1] });
        writer.WriteElement(columns);
        writer.WriteStartElement(new SheetData());
        uint count = 0;
        void WriteRow(params string[] values)
        {
            if (++count > 1048576 || values.Any(v => v.Length > 32767))
                throw new ExcelLimitException();
            writer.WriteStartElement(new Row { RowIndex = count });
            for (int i = 0; i < values.Length; i++)
            {
                // Keep MACs, leading zeroes and formula-like user input as literal text.
                writer.WriteElement(new Cell(new InlineString(new Text(values[i]) { Space = SpaceProcessingModeValues.Preserve }))
                {
                    CellReference = $"{(char)('A' + i)}{count}",
                    DataType = CellValues.InlineString,
                    StyleIndex = count == 1 ? 1U : 0U
                });
            }
            writer.WriteEndElement();
        }

        WriteRow(T("IP"), T("Host"), T("Mac"), T("Status"), T("Description"));
        foreach (var entry in entries)
            WriteRow(entry.IP, entry.Host, entry.Mac, T(entry.Status.ToString()), entry.Description);
        writer.WriteEndElement();
        writer.WriteElement(new AutoFilter { Reference = $"A1:E{count}" });
        writer.WriteEndElement();
    }
}
