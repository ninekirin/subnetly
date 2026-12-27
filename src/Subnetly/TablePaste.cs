using System.Text;
using static Subnetly.Texts;

namespace Subnetly;

internal sealed record TablePaste(int[] Columns, List<TablePaste.Change> Changes, int Skipped)
{
    internal sealed record Change(Entry Before, Entry After);

    // Excel quotes embedded tabs and line breaks. Keep empty rows so positional pastes stay aligned.
    internal static List<string[]> Parse(string text)
    {
        var records = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch != '"') cell.Append(ch);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append(ch); i++; }
                else quoted = false;
            }
            else if (ch == '"' && cell.Length == 0) quoted = true;
            else if (ch is '\t' or '\r' or '\n')
            {
                row.Add(cell.ToString());
                cell.Clear();
                if (ch == '\t') continue;
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                records.Add(row.ToArray());
                row.Clear();
            }
            else cell.Append(ch);
        }
        if (quoted) throw new FormatException(T("UnclosedQuote"));
        if (row.Count > 0 || cell.Length > 0)
        {
            row.Add(cell.ToString());
            records.Add(row.ToArray());
        }
        return records;
    }

    static int Header(string value, IReadOnlyList<Parameter> fields)
    {
        var name = value.Trim();
        var keys = AddressProperties.Columns;
        int standard = Array.FindIndex(keys, k => IsTranslation(k, name) || k.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (standard >= 0) return standard;
        for (int i = 0; i < fields.Count; i++)
            if (string.Equals(name, fields[i].Name, StringComparison.OrdinalIgnoreCase)) return keys.Length + i;
        return -1;
    }

    internal static bool HasHeader(string[] first, IReadOnlyList<Parameter> fields) =>
        first.Any(v => Header(v, fields) == 0) || first.All(v => Header(v, fields) >= 0);

    internal static TablePaste Preview(Store db, Subnet subnet, IReadOnlyList<Parameter> fields,
        List<string[]> records, bool headers, bool skipOccupied, long[] targets, int[] visibleColumns)
    {
        if (records.Count == 0) return new([], [], 0);
        var width = records.Max(r => r.Length);
        int[] columns;
        if (headers)
        {
            columns = records[0].Select(v => Header(v, fields)).ToArray();
            int unknown = Array.IndexOf(columns, -1);
            if (unknown >= 0) throw new FormatException(string.Format(T("UnknownColumn"), records[0][unknown]));
            if (columns.Distinct().Count() != columns.Length) throw new FormatException(T("DuplicateColumn"));
        }
        else columns = visibleColumns.Take(width).ToArray();
        if (columns.Length < width) throw new FormatException(T("ExtraColumns"));
        int ipIndex = Array.IndexOf(columns, 0);
        int start = headers ? 1 : 0;
        var changes = new List<Change>();
        var seen = new HashSet<long>();
        int skipped = 0;
        for (int i = start; i < records.Count; i++)
        {
            var cells = records[i];
            if (cells.All(string.IsNullOrWhiteSpace)) continue;
            try
            {
                long ip;
                if (ipIndex >= 0)
                {
                    try { ip = Network.Parse(cells.ElementAtOrDefault(ipIndex)?.Trim() ?? ""); }
                    catch (FormatException) { throw new FormatException(T("BadAddress")); }
                    if (ip < subnet.Net.Start || ip > subnet.Net.End) throw new FormatException(T("OutsideSubnet"));
                }
                else
                {
                    if (targets.Length == 0) throw new FormatException(T("ChooseCell"));
                    if (i - start >= targets.Length) throw new FormatException(T("ExtraRows"));
                    ip = targets[i - start];
                }
                if (!seen.Add(ip)) throw new FormatException(string.Format(T("DuplicateAddress"), Network.Ip(ip)));
                if (!subnet.Net.Contains(ip)) { skipped++; continue; }
                var prior = db.Entries(subnet, ip, ip).FirstOrDefault() ?? new Entry(ip);
                if (skipOccupied && Workspace.Effective(subnet, prior) != State.Available) { skipped++; continue; }
                var next = prior;
                var existing = AddressProperties.Cells(prior, T(prior.Status.ToString()), fields);
                for (int j = 0; j < cells.Length; j++)
                {
                    int col = columns[j];
                    var value = cells[j];
                    if (col == 0 || string.IsNullOrWhiteSpace(value) || value == existing[col]) continue;
                    // A protected spreadsheet formula copied back unchanged is still the original text.
                    if (value.StartsWith('\'') && value[1..] == existing[col] &&
                        AddressProperties.NeedsPrefix(existing[col])) continue;
                    if (col == 3 && ip == subnet.Router)
                    {
                        if (IsTranslation("Gateway", value)) continue;
                        int pos = value.LastIndexOf(" (", StringComparison.Ordinal);
                        if (pos > 0 && value.EndsWith(')') && IsTranslation("Gateway", value[..pos]))
                        {
                            value = value[(pos + 2)..^1];
                            if (IsTranslation(Workspace.Effective(subnet, prior).ToString(), value)) continue;
                        }
                    }
                    next = AddressProperties.Edit(next, col, value, fields);
                }
                if (next != prior) changes.Add(new(prior, next));
            }
            catch (FormatException ex) { throw new FormatException(string.Format(T("RowIssue"), i + 1, ex.Message)); }
        }
        return new(columns.Where(c => c != 0).Prepend(0).ToArray(), changes, skipped);
    }

    internal void Apply(Store db, Subnet subnet)
    {
        if (Changes.Count == 0) return;
        db.Change(() => db.Import(subnet, Changes.Select(c => c.After)));
    }
}
