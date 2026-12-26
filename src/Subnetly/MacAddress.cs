namespace Subnetly;

public static class MacAddress
{
    // Preserve non-MAC inventory notes, including legacy placeholders.
    public static string Normalize(string value)
    {
        var digits = new string(value.Where(c => c is not (':' or '-' or '.') && !char.IsWhiteSpace(c)).ToArray());
        if (digits.Length != 12 || !digits.All(char.IsAsciiHexDigit)) return value;
        return string.Join(":", digits.ToUpperInvariant().Chunk(2).Select(pair => new string(pair)));
    }
}
