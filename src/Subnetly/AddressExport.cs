using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using static Subnetly.Texts;

namespace Subnetly;

public sealed class ExcelLimitException : Exception;

public enum ExcelLayout { Single, ByValue, Workspace }
public sealed record ExcelOptions(ExcelLayout Layout, string[] Columns, string SheetTitle = "", bool IgnoreSuffix = false);

public static class AddressExport
{
    public static void Save(string path, Store db, Subnet? csvSubnet = null, string titleKey = "Cidr", ExcelOptions? options = null)
    {
        if (!path.EndsWith(csvSubnet == null ? ".xlsx" : ".csv", StringComparison.OrdinalIgnoreCase))
            throw new FormatException();
        var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
        try
        {
            using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.ReadWrite))
            {
                if (csvSubnet == null) WriteWorkbook(stream, db, titleKey, options);
                else
                {
                    using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(true));
                    Csv.Write(writer, db.Entries(csvSubnet));
                }
            }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    internal const string Signature = "Subnetly/1";
    internal const string FieldSignature = "Subnetly/Fields/1";

    internal static string ColumnName(int index)
    {
        var result = "";
        for (int n = index + 1; n > 0; n = (n - 1) / 26) result = (char)('A' + (n - 1) % 26) + result;
        return result;
    }

    internal const string Compact = "Subnetly/2:";
    internal static readonly string[] TitleKeys = ["Cidr", "Name", "Group", "Gateway", "Vlan", "Notes", "IP", "Host", "Mac", "Port", "Description"];

    internal static readonly string[] ReportKeys = ["Group", "Name", "Cidr", "IP", "Mac", "Host", "Status", "Port", "Description", "Gateway", "Vlan", "Notes"];
    internal static string Caption(string key) => key.StartsWith('@') ? key[1..] : T(key);

    static string Value(string key, Subnet s, Entry e, Dictionary<string, string> extra) => key switch
    {
        "Cidr" => s.Net.ToString(),
        "Name" => s.Name,
        "Group" => s.Folder,
        "Gateway" => s.Gateway,
        "Vlan" => s.Vlan,
        "Notes" => s.Notes,
        "IP" => e.IP,
        "Host" => e.Host,
        "Mac" => e.Mac,
        "Status" => T(e.Status.ToString()),
        "Port" => e.Port,
        "Description" => e.Description,
        _ => extra.GetValueOrDefault(key[1..], "")
    };

    static string UniqueTitle(string? title, string fallback, HashSet<string> used)
    {
        title = new string((title ?? "").Select(c => "[]:*?/\\".Contains(c) || char.IsControl(c) ? '-' : c).ToArray()).Trim().Trim((char)39);
        if (string.IsNullOrWhiteSpace(title)) title = fallback;
        for (int i = 1; ; i++)
        {
            string suffix = i == 1 ? "" : $" ({i})";
            var name = title[..Math.Min(title.Length, 31 - suffix.Length)];
            if (char.IsHighSurrogate(name[^1])) name = name[..^1];
            name = name.TrimEnd((char)39) + suffix;
            if (used.Add(name)) return name;
        }
    }

    static void WriteWorkbook(Stream stream, Store db, string titleKey, ExcelOptions? options)
    {
        using var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook);
        var book = document.AddWorkbookPart();
        var sheets = new Sheets();
        var names = new DefinedNames();
        book.Workbook = new Workbook(sheets, names);
        book.AddNewPart<WorkbookStylesPart>().Stylesheet = new Stylesheet(
            new Fonts(new Font(), new Font(new Bold(), new Color { Rgb = "FFFFFFFF" })),
            new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }),
                new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
                new Fill(new PatternFill(new ForegroundColor { Rgb = "FF334B86" }) { PatternType = PatternValues.Solid })),
            new Borders(new Border()),
            new CellStyleFormats(new CellFormat()),
            new CellFormats(new CellFormat(), new CellFormat { FontId = 1U, FillId = 2U, ApplyFont = true, ApplyFill = true }));

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "History" };
        uint id = 0;
        WorksheetPart Add(string title)
        {
            var sheet = book.AddNewPart<WorksheetPart>();
            sheets.Append(new Sheet { SheetId = ++id, Id = book.GetIdOfPart(sheet), Name = title });
            return sheet;
        }

        if (options is { Layout: not ExcelLayout.Workspace })
        {
            names.Remove();
            var columns = options.Columns;
            if (!columns.Contains("IP")) throw new FormatException();
            if (columns.Length > 16384) throw new ExcelLimitException();
            var rows = db.Subnets().SelectMany(s => db.Entries(s).Select(e => (s, e)));
            void Report(string title, IEnumerable<(Subnet s, Entry e)> data)
            {
                IEnumerable<string[]> Records()
                {
                    yield return columns.Select(Caption).ToArray();
                    foreach (var (s, e) in data)
                    {
                        var extra = e.Values();
                        yield return columns.Select(k => Value(k, s, e, extra)).ToArray();
                    }
                }
                WriteSheet(Add(UniqueTitle(title, T("SummarySheet"), used)), Records(), null, columns);
            }
            if (options.Layout == ExcelLayout.Single) Report(options.SheetTitle, rows);
            else
            {
                string GroupTitle((Subnet s, Entry e) item)
                {
                    var title = Value(titleKey, item.s, item.e, item.e.Values()).Trim();
                    if (options.IgnoreSuffix)
                        title = System.Text.RegularExpressions.Regex.Replace(title, @"(?:[(][0-9]+[)]|（[0-9]+）)$", "").TrimEnd();
                    return title.Length == 0 ? T("NoSheetValue") : title;
                }
                foreach (var group in rows.GroupBy(GroupTitle, StringComparer.OrdinalIgnoreCase))
                    Report(group.Key, group);
                if (id == 0) Report(T("SummarySheet"), []);
            }
            return;
        }

        var fields = db.Parameters();
        if (fields.Count > 16378) throw new ExcelLimitException();
        var optionsTitle = T("Fields");
        for (int i = 0; i < fields.Count; i++)
        {
            if (fields[i].Options.Length == 0) continue;
            string column = ColumnName(i);
            names.Append(new DefinedName($"'{optionsTitle}'!${column}$3:${column}${fields[i].Options.Length + 2}") { Name = $"_choices{i}" });
        }
        if (!names.HasChildren) names.Remove();
        used.Add(optionsTitle);
        foreach (var s in db.Subnets().GroupBy(s => s.Folder).SelectMany(g => g))
        {
            var fallback = s.Net.ToString().Replace('/', '-');
            var source = titleKey is "Cidr" or "Name" or "Group" or "Gateway" or "Vlan" or "Notes"
                ? Value(titleKey, s, new Entry(0), [])
                : db.Entries(s).Select(e => Value(titleKey, s, e, e.Values())).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            string title = UniqueTitle(source, fallback, used);
            IEnumerable<string[]> Rows()
            {
                yield return [Compact + s.Net, s.Folder, s.Name, s.Gateway, s.Vlan, s.Notes];
                yield return [T("IP"), T("Host"), T("Mac"), T("Status"), T("Description"), T("Port"), .. fields.Select(f => f.Name)];
                foreach (var e in db.Entries(s))
                {
                    var values = e.Values();
                    yield return [e.IP, e.Host, e.Mac, T(e.Status.ToString()), e.Description, e.Port, .. fields.Select(f => values.GetValueOrDefault(f.Name, ""))];
                }
            }
            WriteSheet(Add(title), Rows(), fields);
        }
        IEnumerable<string[]> Choices()
        {
            yield return [FieldSignature];
            yield return fields.Select(f => f.Name).ToArray();
            int length = fields.Select(f => f.Options.Length).DefaultIfEmpty().Max();
            for (int i = 0; i < length; i++) yield return fields.Select(f => f.Options.ElementAtOrDefault(i) ?? "").ToArray();
        }
        WriteSheet(Add(optionsTitle), Choices(), null);
    }

    static void WriteSheet(WorksheetPart part, IEnumerable<string[]> rows, List<Parameter>? fields, string[]? report = null)
    {
        uint header = report == null ? 2U : 1U;
        using var writer = OpenXmlWriter.Create(part);
        writer.WriteStartElement(new Worksheet());
        writer.WriteElement(new SheetViews(new SheetView(new Pane
        {
            VerticalSplit = header,
            TopLeftCell = $"A{header + 1}",
            ActivePane = PaneValues.BottomLeft,
            State = PaneStateValues.Frozen
        })
        { WorkbookViewId = 0U }));
        var columns = new Columns();
        double[] widths = report?.Select(k => k switch
        {
            "Description" or "Notes" => 44d,
            "Status" or "Vlan" => 16d,
            _ => 24d
        }).ToArray() ?? (fields == null ? [40] : [20, 28, 24, 22, 48, 22]);
        for (uint i = 1; i <= widths.Length; i++)
            columns.Append(new Column { Min = i, Max = i, CustomWidth = true, Width = widths[i - 1] });
        if (report == null) columns.Append(new Column { Min = (uint)widths.Length + 1, Max = 16384U, CustomWidth = true, Width = 32 });
        writer.WriteElement(columns);
        writer.WriteStartElement(new SheetData());
        uint count = 0;
        foreach (var values in rows)
        {
            if (++count > 1048576 || values.Any(v => v.Length > 32767)) throw new ExcelLimitException();
            writer.WriteStartElement(new Row { RowIndex = count, Hidden = count < header });
            for (int i = 0; i < values.Length; i++)
            {
                writer.WriteElement(new Cell(new InlineString(new Text(values[i]) { Space = SpaceProcessingModeValues.Preserve }))
                {
                    CellReference = $"{ColumnName(i)}{count}",
                    DataType = CellValues.InlineString,
                    StyleIndex = count == header ? 1U : 0U
                });
            }
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
        if (report != null)
            writer.WriteElement(new AutoFilter { Reference = $"A1:{ColumnName(report.Length - 1)}{count}" });
        if (fields != null)
        {
            writer.WriteElement(new AutoFilter { Reference = $"A2:{ColumnName(5 + fields.Count)}{count}" });
            var rules = new DataValidations();
            for (int i = 0; i < fields.Count; i++)
            {
                if (fields[i].Options.Length == 0) continue;
                var col = ColumnName(i + 6);
                rules.Append(new DataValidation(new Formula1($"_choices{i}"))
                {
                    Type = DataValidationValues.List,
                    AllowBlank = true,
                    ShowErrorMessage = true,
                    SequenceOfReferences = new ListValue<StringValue> { InnerText = $"{col}3:{col}1048576" }
                });
            }
            if (rules.HasChildren) writer.WriteElement(rules);
        }
        writer.WriteEndElement();
    }
}
