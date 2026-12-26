namespace Subnetly.Tests;

public class StoreTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory().FullName;
    string FileName => Path.Combine(dir, "data.subnetly");
    readonly Subnet subnet = new(0, "A", "Office", new("0.0.0.0/24"), "0.0.0.1");
    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void GroupsAndSparseBackup()
    {
        using var db = new Store(FileName, true);
        var s = subnet with { Id = db.Save(subnet) };
        Assert.Throws<FormatException>(() => db.Save(subnet));
        db.Save(subnet with { Folder = "B" });
        db.Save(s, new Entry(2, State.Assigned, "host"));
        Assert.Equal(2, db.Used(s));
        db.Backup(FileName + ".copy");
        db.Save(s, new Entry(2));
        Assert.Empty(db.Entries(s));
        using var copy = new Store(FileName + ".copy");
        Assert.Equal("host", Assert.Single(copy.Entries(s)).Host);
        Assert.Equal(2, copy.Subnets().Count);
        copy.Delete(s);
        Assert.Empty(copy.Entries(s));
    }

    [Fact]
    public void AtomicImport()
    {
        using var db = new Store(FileName, true);
        var s = subnet with { Id = db.Save(subnet) };
        Assert.Throws<FormatException>(() => db.Import(s, [new(8, State.DHCP), new(255, State.Assigned)]));
        Assert.Empty(db.Entries(s));
    }
}

public class CsvTests
{
    [Fact]
    public void RoundTrip()
    {
        Entry original = new(9, State.Reserved, "測試, \"lab\"", "aa:bb", "one\ntwo");
        using var writer = new StringWriter();
        Csv.Write(writer, [original]);
        Assert.Equal(original, Assert.Single(Csv.Read(new StringReader(writer.ToString()))));
    }
}
