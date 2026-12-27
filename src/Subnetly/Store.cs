using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Subnetly;

public record Subnet(long Id, string Folder, string Name, Network Net, string Gateway = "", string Vlan = "", string Notes = "")
{
    public long? Router => Gateway == "" ? null : Network.Parse(Gateway);
}
public enum State { Available, Assigned, Reserved, DHCP }
public record Entry(long Address, State Status = State.Available, string Host = "", string Mac = "", string Description = "", string Port = "", string Extra = "")
{
    public Dictionary<string, string> Values() => Extra == "" ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(Extra)!;
    public static string Pack(Dictionary<string, string> values) => values.Count == 0 ? "" : JsonSerializer.Serialize(values);
    public string IP => Network.Ip(Address);
}

public record Parameter(string Name, string[] Options);

internal sealed class TablePreferences
{
    public Dictionary<string, double> Widths { get; init; } = [];
    public HashSet<string> Pinned { get; init; } = ["standard:IP"];
    public bool HideAvailable { get; set; }
}

public sealed class FileVersionException(long version) : IOException
{
    public long Version { get; } = version;
}

public sealed partial class Store : IDisposable
{
    private SqliteConnection db;
    public string Path { get; private set; }

    internal TablePreferences View { get; } = new();

    internal void SaveView()
    {
        var json = JsonSerializer.Serialize(View);
        Execute("INSERT OR REPLACE INTO view_settings VALUES(1,@p0)", json);
        viewChanged = Manual && json != savedView;
        Changed?.Invoke();
    }

    public const int FormatVersion = 2;
    public long FileFormat => Scalar("PRAGMA user_version");

    public Store(string path, bool create = false) : this(path, create, false, false) { }

    internal static Store Upgrade(string path) => new(path, false, true, true);

    internal static Store Untitled() => new("", true, false, false, memory: true);

    static SqliteConnection Connection(string path) => new(new SqliteConnectionStringBuilder
    {
        DataSource = path.Length == 0 ? ":memory:" : path,
        Pooling = false,
        ForeignKeys = true,
        Mode = path.Length == 0 ? SqliteOpenMode.Memory : SqliteOpenMode.ReadWrite,
        DefaultTimeout = 2
    }.ToString());

    private Store(string path, bool create, bool upgrade, bool backup, bool memory = false)
    {
        if (!memory) ArgumentException.ThrowIfNullOrEmpty(path);
        Path = path;
        if (create && !memory) File.Open(path, FileMode.CreateNew).Dispose();
        db = Connection(path);
        try
        {
            db.Open();
            if (create)
                Execute("""
                    CREATE TABLE subnets(id INTEGER PRIMARY KEY, folder TEXT, name TEXT, cidr TEXT,
                        gateway TEXT, vlan TEXT, notes TEXT, UNIQUE(folder,cidr));
                    CREATE TABLE entries(subnet INTEGER REFERENCES subnets ON DELETE CASCADE,
                        ip INTEGER, status INTEGER, host TEXT, mac TEXT, description TEXT, PRIMARY KEY(subnet,ip));
                    PRAGMA application_id=1397637716;
                    """);
            if (Scalar("PRAGMA application_id") != 1397637716) throw new InvalidDataException();
            var version = FileFormat;
            if (version != FormatVersion)
            {
                if (version is < 0 or > FormatVersion || (!create && !upgrade))
                    throw new FileVersionException(version);
                if (backup) Backup($"{path}.v{version}.{DateTime.UtcNow:yyyyMMddHHmmssfff}.subnetly");
                using var tx = db.BeginTransaction();
                if (version == 0) Execute("""
                    ALTER TABLE entries ADD COLUMN port TEXT NOT NULL DEFAULT '';
                    ALTER TABLE entries ADD COLUMN extra TEXT NOT NULL DEFAULT '';
                    ALTER TABLE subnets ADD COLUMN position INTEGER NOT NULL DEFAULT 0;
                    CREATE TABLE parameters(name TEXT PRIMARY KEY COLLATE NOCASE, choices TEXT NOT NULL);
                    """);
                Execute("CREATE TABLE view_settings(id INTEGER PRIMARY KEY CHECK(id=1), settings TEXT NOT NULL)");
                Execute($"PRAGMA user_version={FormatVersion}");
                _ = Subnets();
                _ = Parameters();
                _ = Scalar("SELECT count(*) FROM entries WHERE 0");

                tx.Commit();
            }
            _ = Subnets();
            _ = Scalar("SELECT count(*) FROM entries WHERE 0");
            using var settings = Command("SELECT settings FROM view_settings WHERE id=1");
            if (settings.ExecuteScalar() is string json)
            {
                var view = JsonSerializer.Deserialize<TablePreferences>(json);
                if (view is { Widths: not null, Pinned: not null }) View = view;
            }
            if (memory) savedView = JsonSerializer.Serialize(View);
        }
        catch { Dispose(); throw; }
    }

    private SqliteCommand Command(string sql, params object[] values)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        for (int i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue($"@p{i}", values[i]);
        return cmd;
    }

    private long Scalar(string sql, params object[] args)
    {
        using var cmd = Command(sql, args);
        return (long)cmd.ExecuteScalar()!;
    }

    private void Execute(string sql, params object[] args)
    {
        using var cmd = Command(sql, args);
        cmd.ExecuteNonQuery();
    }

    public List<Subnet> Subnets()
    {
        using var cmd = Command("SELECT * FROM subnets ORDER BY position,folder,name,cidr");
        using var r = cmd.ExecuteReader();
        List<Subnet> result = [];
        while (r.Read()) result.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), new(r.GetString(3)), r.GetString(4), r.GetString(5), r.GetString(6)));
        return result;
    }

    public long Save(Subnet s)
    {
        if (s.Router is long g && !s.Net.Contains(g) ||
            !ValidVlan(s.Vlan) || ExcludedAddresses(s.Id, s.Net) > 0)
            throw new FormatException();
        try
        {
            Execute(s.Id == 0 ? "INSERT INTO subnets VALUES(NULL,@p0,@p1,@p2,@p3,@p4,@p5,(SELECT COALESCE(MAX(position),0)+1 FROM subnets))" :
                "UPDATE subnets SET folder=@p0,name=@p1,cidr=@p2,gateway=@p3,vlan=@p4,notes=@p5 WHERE id=@p6",
                s.Folder, s.Name, s.Net.ToString(), s.Gateway, s.Vlan, s.Notes, s.Id);
        }
        catch (SqliteException e) when (e.SqliteErrorCode == 19) { throw new FormatException(); }
        return s.Id == 0 ? Scalar("SELECT last_insert_rowid()") : s.Id;
    }

    public void DeleteGroup(string folder) => Execute("DELETE FROM subnets WHERE folder=@p0", folder);

    public void Delete(Subnet s) => Execute("DELETE FROM subnets WHERE id=@p0", s.Id);

    public void Save(Subnet s, Entry e)
    {
        if (!s.Net.Contains(e.Address) || !Enum.IsDefined(e.Status)) throw new FormatException();
        if (e == new Entry(e.Address))
            Execute("DELETE FROM entries WHERE subnet=@p0 AND ip=@p1", s.Id, e.Address);
        else
            Execute("INSERT OR REPLACE INTO entries VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)",
                s.Id, e.Address, (int)e.Status, e.Host, MacAddress.Normalize(e.Mac), e.Description, e.Port, e.Extra);
    }

    public long Used(Subnet s) => Scalar("SELECT count(*) FROM entries WHERE subnet=@p0 AND status<>0 AND ip<>@p1",
        s.Id, s.Router ?? -1) + (s.Router.HasValue ? 1 : 0);

    // Include an implicit gateway once, even when it has no stored address row.
    internal IEnumerable<Entry> Occupied(Subnet s, long offset = 0, int limit = -1)
    {
        using var cmd = Command("""
            SELECT * FROM entries WHERE subnet=@p0 AND (status<>0 OR ip=@p1)
            UNION ALL
            SELECT @p0, @p1, 0, '', '', '', '', ''
            WHERE @p1>=0 AND NOT EXISTS (SELECT 1 FROM entries WHERE subnet=@p0 AND ip=@p1)
            ORDER BY 2 LIMIT @p2 OFFSET @p3
            """, s.Id, s.Router ?? -1, limit, offset);
        using var r = cmd.ExecuteReader();
        while (r.Read()) yield return ReadEntry(r);
    }

    public IEnumerable<Entry> Entries(Subnet s, long first = 0, long last = uint.MaxValue)
    {
        using var cmd = Command("SELECT * FROM entries WHERE subnet=@p0 AND ip BETWEEN @p1 AND @p2 ORDER BY ip", s.Id, first, last);
        using var r = cmd.ExecuteReader();
        while (r.Read()) yield return ReadEntry(r);
    }

    static Entry ReadEntry(SqliteDataReader r) => new(r.GetInt64(1), (State)r.GetInt32(2), r.GetString(3), MacAddress.Normalize(r.GetString(4)), r.GetString(5), r.GetString(6), r.GetString(7));

    public void Import(Subnet s, IEnumerable<Entry> rows, bool preserveDetails = false)
    {
        using var tx = db.BeginTransaction();
        foreach (var e in rows)
        {
            var prior = preserveDetails ? Entries(s, e.Address, e.Address).FirstOrDefault() : null;
            Save(s, prior == null ? e : e with { Port = prior.Port, Extra = prior.Extra });
        }
        tx.Commit();
    }

    internal Store SaveAs(string destination)
    {
        WriteCopy(destination);
        return new Store(destination);
    }

    void WriteCopy(string destination)
    {
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (Path.Length != 0 && System.IO.Path.GetFullPath(Path).Equals(System.IO.Path.GetFullPath(destination), comparison)
            || new[] { "-wal", "-shm", "-journal" }.Any(suffix => File.Exists(destination + suffix)))
            throw new IOException();
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Backup(temp);
            using (var check = new Store(temp)) _ = check.Subnets();
            File.Move(temp, destination, true);
        }
        finally { File.Delete(temp); }
    }

    internal void CopyTo(Store target) => db.BackupDatabase(target.db);

    public void Backup(string path)
    {
        using var target = new Store(path, true);
        CopyTo(target);
    }
    public List<Parameter> Parameters()
    {
        using var cmd = Command("SELECT name,choices FROM parameters ORDER BY rowid");
        using var r = cmd.ExecuteReader();
        List<Parameter> fields = [];
        while (r.Read()) fields.Add(new(r.GetString(0), JsonSerializer.Deserialize<string[]>(r.GetString(1))!));
        return fields;
    }

    public void Define(Parameter field)
    {
        if (string.IsNullOrWhiteSpace(field.Name) || field.Name.Length > 120 || field.Options.Any(string.IsNullOrWhiteSpace))
            throw new FormatException();
        Execute("INSERT INTO parameters VALUES(@p0,@p1) ON CONFLICT(name) DO UPDATE SET choices=excluded.choices",
            field.Name, JsonSerializer.Serialize(field.Options.Distinct()));
    }

    public void UpdateParameters(IReadOnlyList<(string? Original, Parameter Field)> fields)
    {
        var oldFields = Parameters();
        var mapping = fields.Where(f => f.Original != null).ToDictionary(f => f.Original!, f => f.Field.Name);
        var removed = oldFields.Select(f => f.Name).Except(mapping.Keys).ToHashSet();
        if (mapping.Keys.Any(key => !oldFields.Any(f => f.Name == key)) ||
            fields.Select(f => f.Field.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != fields.Count)
            throw new FormatException();

        using var tx = db.BeginTransaction();
        Execute("DELETE FROM parameters");
        foreach (var (_, field) in fields) Define(field);
        if (removed.Count > 0 || mapping.Any(pair => pair.Key != pair.Value))
        {
            var updates = new List<(long Subnet, long Address, string Values)>();
            using (var command = Command("SELECT subnet,ip,extra FROM entries WHERE extra<>''"))
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    var values = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(2))!;
                    if (!values.Keys.Any(key => removed.Contains(key) || mapping.TryGetValue(key, out var target) && key != target)) continue;
                    var updated = new Dictionary<string, string>();
                    foreach (var (key, value) in values)
                        if (!removed.Contains(key) && !updated.TryAdd(mapping.GetValueOrDefault(key, key), value)) throw new FormatException();
                    updates.Add((reader.GetInt64(0), reader.GetInt64(1), Entry.Pack(updated)));
                }
            }
            foreach (var (subnet, address, values) in updates)
                Execute("UPDATE entries SET extra=@p0 WHERE subnet=@p1 AND ip=@p2", values, subnet, address);
            if (removed.Count > 0)
                Execute("DELETE FROM entries WHERE status=0 AND host='' AND mac='' AND description='' AND port='' AND extra=''");
        }
        tx.Commit();
    }

    public void RenameGroup(string from, string to)
    {
        if (from == to) return;
        if (to == "" || Subnets().Any(s => s.Folder == to)) throw new FormatException();
        Execute("UPDATE subnets SET folder=@p0 WHERE folder=@p1", to, from);
    }

    public void Reorder(IEnumerable<Subnet> ordered)
    {
        using var tx = db.BeginTransaction();
        int pos = 0;
        foreach (var s in ordered) Execute("UPDATE subnets SET position=@p0 WHERE id=@p1", ++pos, s.Id);
        tx.Commit();
    }

    public void Dispose()
    {
        ClearHistory();
        disk?.Dispose();
        db.Dispose();
    }
}
