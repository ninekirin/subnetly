namespace Subnetly;

public static class MacAddress
{
    // Preserve non-MAC inventory notes, including legacy placeholders.
    public static string Normalize(string value)
    {
        var parts = value.Trim().Split('.');
        if (parts.Length == 6)
        {
            var bytes = new byte[6];
            for (int i = 0; i < bytes.Length; i++)
                if (parts[i].Length is < 1 or > 3 || !parts[i].All(char.IsAsciiDigit) || !byte.TryParse(parts[i], out bytes[i])) return value;
            return string.Join(":", bytes.Select(b => b.ToString("X2")));
        }
        var digits = new string(value.Where(c => c is not (':' or '-' or '.') && !char.IsWhiteSpace(c)).ToArray());
        if (digits.Length != 12 || !digits.All(char.IsAsciiHexDigit)) return value;
        return string.Join(":", digits.ToUpperInvariant().Chunk(2).Select(pair => new string(pair)));
    }
}

internal static class MacVendor
{
    static readonly Lazy<Dictionary<string, string>> Vendors = new(Load);

    static Dictionary<string, string> Load()
    {
        using var data = typeof(MacVendor).Assembly.GetManifestResourceStream("Subnetly.Resources.vendors.tsv.gz")!;
        using var gzip = new System.IO.Compression.GZipStream(data, System.IO.Compression.CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.ReadLine() is string line)
        {
            int split = line.IndexOf('\t');
            result.Add(line[..split], line[(split + 1)..]);
        }
        return result;
    }

    internal static string Lookup(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var mac = MacAddress.Normalize(value).Replace(":", "");
        if (mac.Length != 12 || !mac.All(char.IsAsciiHexDigit)) return Texts.T("InvalidMac");
        var first = Convert.ToByte(mac[..2], 16);
        if ((first & 1) != 0 || mac == "000000000000") return Texts.T("SpecialMac");
        if ((first & 2) != 0) return Texts.T("LocalMac");
        var catalog = Vendors.Value;
        var name = catalog.GetValueOrDefault(mac[..9]) ?? catalog.GetValueOrDefault(mac[..7]) ?? catalog.GetValueOrDefault(mac[..6]);
        return name switch
        {
            null or "IEEE Registration Authority" => Texts.T("UnknownVendor"),
            "Private" => Texts.T("PrivateVendor"),
            _ => name
        };
    }
}
