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
