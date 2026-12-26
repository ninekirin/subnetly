using CommunityToolkit.Mvvm.ComponentModel;
using System.Text.Json;

namespace Subnetly;

public record Preferences(string Language = "", int Theme = 0, string FileName = "")
{
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Subnetly");
    static string Config => Path.Combine(Home, "settings.json");
    public static Preferences Load()
    {
        Directory.CreateDirectory(Home);
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Config)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { return new(); }
    }
    public void Save() => File.WriteAllText(Config, JsonSerializer.Serialize(this));
}

public partial class Workspace : ObservableObject, IDisposable
{
    public Preferences Options { get; private set; } = new();
    public Store Data { get; private set; } = null!;
    public bool OpenFailed { get; }
    [ObservableProperty] private Subnet? current;
    [ObservableProperty] private long page;
    [ObservableProperty] private string query = "";
    [ObservableProperty] private State? filter;
    [ObservableProperty] private bool table;
    public long Pages => ((Current?.Net.Total ?? 1) + 255) / 256;
    public long Offset => Current!.Net.Start + Page * 256;

    public Workspace(Store store)
    {
        Data = store;
        Select(store.Subnets().FirstOrDefault());
    }

    public Workspace()
    {
        Options = Preferences.Load();
        Texts.Language = Options.Language;
        if (Options.FileName.Length > 0)
        {
            try { Open(new Store(Options.FileName)); return; }
            catch { OpenFailed = true; }
        }
        var path = Path.Combine(Preferences.Home, "Subnetly.subnetly");
        try { Open(new Store(path, !File.Exists(path))); }
        catch
        {
            OpenFailed = true;
            Open(new Store(Path.Combine(Preferences.Home, $"{Guid.NewGuid()}.subnetly"), true));
        }
    }

    public void Open(Store db)
    {
        var first = db.Subnets().FirstOrDefault();
        Data?.Dispose();
        Data = db;
        Options = Options with { FileName = db.Path };
        Select(first);
        Options.Save();
    }

    public void Configure(string language, int theme)
    {
        Options = Options with { Language = language, Theme = theme };
        Options.Save();
        Texts.Language = language;
    }

    public void Select(Subnet? s)
    {
        Current = s;
        Page = 0;
        Query = "";
        Filter = null;
    }

    public static State Effective(Subnet s, Entry e) =>
        s.Router == e.Address && e.Status == State.Available ? State.Reserved : e.Status;

    // Search only stored rows across pages, never enumerate an entire IPv4 range.
    public bool FindNext()
    {
        var s = Current!;
        if (Query.Length == 0 && Filter is null or State.Available) return false;
        var next = Offset + 256;
        var candidates = Data.Entries(s, next).Concat(Data.Entries(s, 0, next - 1));
        foreach (var e in candidates)
        {
            if (Filter != null && Effective(s, e) != Filter) continue;
            if (!Matches(e)) continue;
            Page = (e.Address - s.Net.Start) / 256;
            return true;
        }
        return false;
    }

    private bool Matches(Entry e) => Query.Length == 0 ||
        $"{e.IP} {e.Host} {e.Mac} {e.Description}".Contains(Query, StringComparison.OrdinalIgnoreCase);

    public IEnumerable<Entry> Visible()
    {
        var s = Current!;
        var last = Math.Min(Offset + 255, s.Net.End);
        var records = Data.Entries(s, Offset, last).ToDictionary(e => e.Address);
        for (long ip = Offset; ip <= last; ip++)
        {
            var e = records.GetValueOrDefault(ip) ?? new Entry(ip);
            if (Filter != null && (!s.Net.Contains(ip) || Effective(s, e) != Filter)) continue;
            if (Query.Length == 0 || $"{e.IP} {e.Host} {e.Mac} {e.Description}".Contains(Query, StringComparison.OrdinalIgnoreCase))
                yield return e;
        }
    }

    public void Dispose() => Data.Dispose();
}
