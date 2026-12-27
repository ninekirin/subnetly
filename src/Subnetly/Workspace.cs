using CommunityToolkit.Mvvm.ComponentModel;
using System.Text.Json;

namespace Subnetly;

public record Preferences(string Language = "", int Theme = 0, string FileName = "", bool Closed = false, bool AutoCheck = true, DateTimeOffset CheckedAt = default, bool UseSystemProxy = true, string Palette = "ClassicBlue", string[]? RecentFiles = null, bool AutoSave = true)
{
    internal static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal Preferences Remember(string path) => this with
    {
        FileName = path,
        Closed = false,
        RecentFiles = (RecentFiles ?? []).Prepend(path).Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(PathComparer).Take(10).ToArray()
    };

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
    Store? active;
    public Store Data => active ?? throw new InvalidOperationException();
    public bool IsOpen => active != null;
    public bool IsDirty => active?.IsDirty == true;
    public bool IsUntitled => active?.Path.Length == 0;
    void DocumentChanged() => OnPropertyChanged(nameof(IsDirty));

    internal void SetAutoSave(bool enabled)
    {
        active?.SetManual(!enabled);
        Options = Options with { AutoSave = enabled };
        if (persistSettings) Options.Save();
    }

    internal void SaveDocument(string? destination = null)
    {
        if (destination == null) Data.SaveDocument();
        else
        {
            Data.SaveDocumentAs(destination);
            Options = Options.Remember(Path.GetFullPath(Data.Path));
            if (persistSettings) Options.Save();
        }
    }

    public void CloseFile()
    {
        Options = Options with { Closed = true, FileName = "" };
        if (persistSettings) Options.Save();
        active?.Dispose();
        active = null;
        Select(null);
    }
    internal void Forget(string path)
    {
        Options = Options with { RecentFiles = (Options.RecentFiles ?? []).Where(p => !Preferences.PathComparer.Equals(p, path)).ToArray() };
        if (Preferences.PathComparer.Equals(path, Options.FileName))
            Options = Options with { FileName = "", Closed = true };
        if (persistSettings) Options.Save();
    }
    [ObservableProperty] private Subnet? current;
    [ObservableProperty] private long page;
    [ObservableProperty] private string query = "";
    [ObservableProperty] private State? filter;
    [ObservableProperty] private bool table = true;
    public bool HideAvailable { get; set; }
    public bool Compact => Table && HideAvailable;
    bool Filtered => Filter != null || Query.Length != 0;
    IEnumerable<Entry> MatchingOccupied() => Data.Occupied(Current!)
        .Where(e => (Filter == null || Effective(Current!, e) == Filter) && Matches(e));
    public long Pages
    {
        get
        {
            if (!Compact || Current == null) return ((Current?.Net.Total ?? 1) + 255) / 256;
            long count = Filtered ? MatchingOccupied().LongCount() : Data.Used(Current);
            return Math.Max(1, (count + 255) / 256);
        }
    }

    partial void OnTableChanged(bool value)
    {
        if (HideAvailable) Page = 0;
    }
    public long Offset => Current!.Net.Start + Page * 256;

    public Workspace(Store store) => Open(store);

    public Workspace()
    {
        persistSettings = true;
        Options = Preferences.Load();
        if (!Options.Closed && !string.IsNullOrEmpty(Options.FileName)) Options = Options.Remember(Options.FileName);
        Texts.Language = Options.Language;
    }

    internal string? StartupFile()
    {
        if (Options.Closed) return null;
        if (Options.FileName.Length > 0) return Options.FileName;
        var path = Path.Combine(Preferences.Home, "Subnetly.subnetly");
        if (!File.Exists(path)) Open(Options.AutoSave ? new Store(path, true) : Store.Untitled());
        return IsOpen ? null : path;
    }

    public void Open(Store db)
    {
        try { db.SetManual(!Options.AutoSave); }
        catch { db.Dispose(); throw; }
        var first = db.Subnets().FirstOrDefault();
        active?.Dispose();
        active = db;
        db.Changed += DocumentChanged;
        HideAvailable = db.View.HideAvailable;
        Options = IsUntitled ? Options with { Closed = true, FileName = "" } : Options.Remember(Path.GetFullPath(db.Path));
        Select(first);
        if (persistSettings) Options.Save();
    }

    internal void SetUpdateProxy(bool enabled)
    {
        Options = Options with { UseSystemProxy = enabled };
        if (persistSettings) Options.Save();
    }

    readonly bool persistSettings;
    internal void MarkChecked()
    {
        Options = Options with { CheckedAt = DateTimeOffset.UtcNow };
        if (persistSettings) Options.Save();
    }

    public void Configure(string language, int theme, bool autoCheck, string palette)
    {
        Options = Options with { Language = language, Theme = theme, AutoCheck = autoCheck, Palette = palette };
        if (persistSettings) Options.Save();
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
        if (Compact)
        {
            var pages = Pages;
            Page = (Page + 1) % pages;
            return pages > 1;
        }
        if (!HideAvailable && Query.Length == 0 && Filter is null or State.Available) return false;
        var next = Offset + 256;
        var candidates = Data.Entries(s, next).Concat(Data.Entries(s, 0, next - 1));
        foreach (var e in candidates)
        {
            if (HideAvailable && Effective(s, e) == State.Available) continue;
            if (Filter != null && Effective(s, e) != Filter) continue;
            if (!Matches(e)) continue;
            Page = (e.Address - s.Net.Start) / 256;
            return true;
        }
        return false;
    }

    private bool Matches(Entry e) => Query.Length == 0 ||
        $"{e.IP} {e.Host} {e.Mac} {e.Description} {e.Port} {string.Join(" ", e.Values().Values)}".Contains(Query, StringComparison.OrdinalIgnoreCase);

    public IEnumerable<Entry> Visible()
    {
        var s = Current!;
        if (Compact)
        {
            var rows = Filtered ? MatchingOccupied().Skip(checked((int)(Page * 256))).Take(256)
                : Data.Occupied(s, Page * 256, 256);
            foreach (var row in rows) yield return row;
            yield break;
        }
        var last = Math.Min(Offset + 255, s.Net.End);
        var records = Data.Entries(s, Offset, last).ToDictionary(e => e.Address);
        for (long ip = Offset; ip <= last; ip++)
        {
            var e = records.GetValueOrDefault(ip) ?? new Entry(ip);
            if (HideAvailable && s.Net.Contains(ip) && Effective(s, e) == State.Available) continue;
            if (Filter != null && (!s.Net.Contains(ip) || Effective(s, e) != Filter)) continue;
            if (Matches(e))
                yield return e;
        }
    }

    public void Dispose() => active?.Dispose();
}
