using static Subnetly.Texts;

namespace Subnetly;

internal static partial class AddressProperties
{
    internal static readonly string[] Columns = ["IP", "Mac", "Host", "Status", "Port", "Description"];

    internal static string[] Titles(IEnumerable<Parameter> fields) =>
        [.. Columns.Select(T), .. fields.Select(f => f.Name)];

    internal static string[] Cells(Entry entry, string status, IEnumerable<Parameter> fields)
    {
        var values = entry.Values();
        return [entry.IP, entry.Mac, entry.Host, status, entry.Port, entry.Description,
            .. fields.Select(f => values.GetValueOrDefault(f.Name, ""))];
    }

    // Keep embedded tabs and line breaks in one spreadsheet cell and treat formulas as text.
    internal static bool NeedsPrefix(string value) => value.TrimStart() is ['=' or '+' or '-' or '@', ..];

    static string Cell(string value)
    {
        if (NeedsPrefix(value)) value = "'" + value;
        return value.IndexOfAny(['\t', '\r', '\n', '"']) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    internal static string Row(IEnumerable<string> cells) => string.Join('\t', cells.Select(Cell));

    internal static string ClipboardText(Entry entry, string status, IReadOnlyList<Parameter> fields)
    {
        var keys = Titles(fields);
        keys[0] = T("PropertyIP");
        var values = Cells(entry, status, fields);
        return string.Join(Environment.NewLine + Environment.NewLine, keys.Zip(values)
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Second))
            .Select(pair => string.Format(T("PropertyLine"), pair.First, pair.Second)));
    }
}
