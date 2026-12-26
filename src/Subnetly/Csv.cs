using Microsoft.VisualBasic.FileIO;

namespace Subnetly;

public static class Csv
{
    const string Header = "IP Address,Hostname,MAC Address,Status,Description";

    public static void Write(TextWriter writer, IEnumerable<Entry> entries)
    {
        static string Quote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        writer.WriteLine(Header);
        foreach (var e in entries)
            writer.WriteLine(string.Join(',', e.IP, Quote(e.Host), Quote(e.Mac), e.Status.ToString(), Quote(e.Description)));
    }

    public static IEnumerable<Entry> Read(TextReader reader)
    {
        using var parser = new TextFieldParser(reader) { TrimWhiteSpace = false };
        parser.SetDelimiters(",");
        if (parser.ReadLine()?.Trim() != Header) throw new FormatException();
        while (!parser.EndOfData)
        {
            var row = parser.ReadFields();
            if (row?.Length != 5 || !Enum.TryParse<State>(row[3], true, out var status) || !Enum.IsDefined(status))
                throw new FormatException();
            yield return new(Network.Parse(row[0]), status, row[1], row[2], row[4]);
        }
    }
}
