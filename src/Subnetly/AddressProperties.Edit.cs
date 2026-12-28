using static Subnetly.Texts;

namespace Subnetly;

internal static partial class AddressProperties
{
    internal static Entry ClearCells(Entry entry, int[] columns, IReadOnlyList<Parameter> fields)
    {
        Dictionary<string, string>? extras = null;
        foreach (int column in columns)
        {
            if (column == 0) continue;
            if (column >= Columns.Length)
            {
                extras ??= entry.Values();
                extras.Remove(fields[column - Columns.Length].Name);
            }
            else
                entry = column == 3 ? entry with { Status = State.Available } : Edit(entry, column, "", fields);
        }
        return extras == null ? entry : entry with { Extra = Entry.Pack(extras) };
    }

    internal static Entry Edit(Entry original, int column, string value, IReadOnlyList<Parameter> fields)
    {
        value = value.Trim();
        switch (column)
        {
            case 1:
                var mac = MacAddress.Normalize(value);
                if (mac.Length > 0 && (mac.Length != 17 || mac.Split(':').Length != 6 ||
                    mac.Split(':').Any(s => s.Length != 2 || !s.All(char.IsAsciiHexDigit))))
                    throw new FormatException(T("InvalidMac"));
                return original with { Mac = mac };
            case 2: return original with { Host = value };
            case 3:
                foreach (var status in Enum.GetValues<State>())
                    if (IsTranslation(status.ToString(), value)) return original with { Status = status };
                throw new FormatException(T("BadStatus"));
            case 4: return original with { Port = value };
            case 5: return original with { Description = value };
            default:
                var field = fields[column - Columns.Length];
                var values = original.Values();
                if (value == "") values.Remove(field.Name);
                else
                {
                    if (field.Options.Length > 0 && !field.Options.Contains(value) && values.GetValueOrDefault(field.Name) != value)
                        throw new FormatException(string.Format(T("BadChoice"), field.Name));
                    values[field.Name] = value;
                }
                return original with { Extra = Entry.Pack(values) };
        }
    }
}
