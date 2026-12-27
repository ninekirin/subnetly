namespace Subnetly;

public sealed record Network
{
    public static long Parse(string ip)
    {
        var bytes = ip.Split('.');
        if (bytes.Length != 4 || bytes.Any(b => !byte.TryParse(b, System.Globalization.NumberStyles.None, null, out _) || b.Length > 1 && b[0] == '0'))
            throw new FormatException();
        return bytes.Aggregate(0L, (n, b) => n * 256 + byte.Parse(b));
    }

    public static string Ip(long n) => $"{n >> 24}.{n >> 16 & 255}.{n >> 8 & 255}.{n & 255}";
    public int Prefix { get; }
    public long Total => 1L << (32 - Prefix);
    public long Mask => (1L << 32) - Total;
    public long Start { get; }
    public long End => Start + Total - 1;
    public long First => Prefix >= 31 ? Start : Start + 1;
    public long Last => Prefix >= 31 ? End : End - 1;
    public long Usable => Last - First + 1;
    public bool Contains(long ip) => ip >= First && ip <= Last;
    public override string ToString() => $"{Ip(Start)}/{Prefix}";

    public Network(string cidr)
    {
        var parts = cidr.Trim().Split('/');
        if (parts.Length != 2 || !int.TryParse(parts[1], out int prefix) || prefix is < 0 or > 32)
            throw new FormatException();
        Prefix = prefix;
        Start = Parse(parts[0]) & Mask;
    }
}
