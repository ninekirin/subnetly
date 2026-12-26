using Microsoft.Data.Sqlite;

namespace Subnetly;

public record Subnet(long Id, string Folder, string Name, Network Net, string Gateway = "", string Vlan = "", string Notes = "")
{
    public long? Router => Gateway == "" ? null : Network.Parse(Gateway);
}
public enum State { Available, Assigned, Reserved, DHCP }
public record Entry(long Address, State Status = State.Available, string Host = "", string Mac = "", string Description = "")
{
    public string IP => Network.Ip(Address);
}

public sealed class Store : IDisposable
{
    private readonly SqliteConnection db;
    public string Path { get; }

    public Store(string path, bool create = false)
    {
        Path = path;
        if (create) File.Open(path, FileMode.CreateNew).Dispose();
        db = new(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
            ForeignKeys = true,
            Mode = SqliteOpenMode.ReadWrite,
            DefaultTimeout = 2
        }.ToString());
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
            _ = Subnets();
            _ = Scalar("SELECT count(*) FROM entries WHERE 0");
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
        using var cmd = Command("SELECT * FROM subnets ORDER BY folder,name,cidr");
        using var r = cmd.ExecuteReader();
        List<Subnet> result = [];
        while (r.Read()) result.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), new(r.GetString(3)), r.GetString(4), r.GetString(5), r.GetString(6)));
        return result;
    }

    public long Save(Subnet s)
    {
        if (s.Router is long g && !s.Net.Contains(g) ||
            s.Vlan != "" && (!int.TryParse(s.Vlan, out var v) || v is < 1 or > 4094) ||
            Scalar("SELECT count(*) FROM entries WHERE subnet=@p0 AND ip NOT BETWEEN @p1 AND @p2", s.Id, s.Net.First, s.Net.Last) > 0)
            throw new FormatException();
        try
        {
            Execute(s.Id == 0 ? "INSERT INTO subnets VALUES(NULL,@p0,@p1,@p2,@p3,@p4,@p5)" :
                "UPDATE subnets SET folder=@p0,name=@p1,cidr=@p2,gateway=@p3,vlan=@p4,notes=@p5 WHERE id=@p6",
                s.Folder, s.Name, s.Net.ToString(), s.Gateway, s.Vlan, s.Notes, s.Id);
        }
        catch (SqliteException e) when (e.SqliteErrorCode == 19) { throw new FormatException(); }
        return s.Id == 0 ? Scalar("SELECT last_insert_rowid()") : s.Id;
    }

    public void Delete(Subnet s) => Execute("DELETE FROM subnets WHERE id=@p0", s.Id);

    public void Save(Subnet s, Entry e)
    {
        if (!s.Net.Contains(e.Address) || !Enum.IsDefined(e.Status)) throw new FormatException();
        if (e == new Entry(e.Address))
            Execute("DELETE FROM entries WHERE subnet=@p0 AND ip=@p1", s.Id, e.Address);
        else
            Execute("INSERT OR REPLACE INTO entries VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",
                s.Id, e.Address, (int)e.Status, e.Host, e.Mac, e.Description);
    }

    public long Used(Subnet s) => Scalar("SELECT count(*) FROM entries WHERE subnet=@p0 AND status<>0 AND ip<>@p1",
        s.Id, s.Router ?? -1) + (s.Router.HasValue ? 1 : 0);

    public IEnumerable<Entry> Entries(Subnet s, long first = 0, long last = uint.MaxValue)
    {
        using var cmd = Command("SELECT * FROM entries WHERE subnet=@p0 AND ip BETWEEN @p1 AND @p2 ORDER BY ip", s.Id, first, last);
        using var r = cmd.ExecuteReader();
        while (r.Read()) yield return new(r.GetInt64(1), (State)r.GetInt32(2), r.GetString(3), r.GetString(4), r.GetString(5));
    }

    public void Import(Subnet s, IEnumerable<Entry> rows)
    {
        using var tx = db.BeginTransaction();
        foreach (var e in rows) Save(s, e);
        tx.Commit();
    }

    public void Backup(string path)
    {
        using var target = new Store(path, true);
        db.BackupDatabase(target.db);
    }
    public void Dispose() => db.Dispose();
}
