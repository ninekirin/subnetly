using System.Globalization;

namespace Subnetly;

public static class Texts
{
    private static readonly Dictionary<string, string[]> Rows = Load();
    public static string[] Languages => Rows["key"].Skip(1).ToArray();
    public static string Language { get; set; } = "";

    private static Dictionary<string, string[]> Load()
    {
        using var reader = new StreamReader(typeof(Texts).Assembly.GetManifestResourceStream("Subnetly.Resources.strings.txt")!);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd().Split('|')).ToDictionary(row => row[0]);
    }

    public static bool IsTranslation(string key, string value) => Rows[key].Skip(1).Contains(value, StringComparer.OrdinalIgnoreCase);

    public static string T(string key)
    {
        var culture = Language == "" ? CultureInfo.CurrentUICulture.Name : Language;
        int index = Array.IndexOf(Rows["key"], culture);
        if (index < 1 && culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            index = culture.EndsWith("TW") ? 4 : culture.Contains("Hant") || culture.EndsWith("MO") ? 3 : 2;
        return Rows[key][Math.Max(index, 1)];
    }
}
