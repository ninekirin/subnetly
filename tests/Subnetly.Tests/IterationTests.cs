namespace Subnetly.Tests;

public class IterationTests : IDisposable
{
    readonly DirectoryInfo dir = Directory.CreateTempSubdirectory();
    string FileAt(string name) => Path.Combine(dir.FullName, name);
    public void Dispose() => dir.Delete(true);

    [Fact]
    public void OrderingMetadataAndHistory()
    {
        using var db = new Store(FileAt("data"), true);
        db.Save(new(0, "A", "a", new("10.1.0.0/24")));
        db.Save(new(0, "B", "b", new("10.1.0.0/24")));
        db.Reorder(db.Subnets().AsEnumerable().Reverse());
        var first = db.Subnets()[0];
        Assert.Equal("B", first.Folder);
        db.Change(() => db.RenameGroup("B", "C"));
        var entry = new Entry(first.Net.First, State.Assigned, Port: "SW-01 / Gi1", Extra: Entry.Pack(new() { { "Type", "AP" } }));
        db.Change(() => db.Save(first, entry));
        db.Step(false);
        Assert.Empty(db.Entries(first));
        db.Step(false);
        Assert.Equal("B", db.Subnets()[0].Folder);
        db.Step(true);
        db.Step(true);
        Assert.Equal(entry, db.Entries(first).Single());
        db.Step(false);
        db.Change(() => db.Define(new("Type", ["AP"])));
        Assert.False(db.CanRedo);
        Assert.Equal("AP", db.Parameters().Single().Options.Single());
    }
}

public class MacTests
{
    [Theory]
    [InlineData("aabbccDDeeff")]
    [InlineData("aabb.ccdd.eeff")]
    [InlineData("AA-BB-CC-DD-EE-FF")]
    [InlineData("aa:bb:cc:dd:ee:ff")]
    public void Canonical(string input) => Assert.Equal("AA:BB:CC:DD:EE:FF", MacAddress.Normalize(input));
}

public class RoundTripTests
{
    [Fact]
    public void WorkbookPreservesGroupsEmptyNetworksAndChoices()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "a"), true);
            db.Define(new("设备类型", ["AP", "SW"]));
            db.Define(new("管理IP", []));
            var s = new Subnet(0, "A", "N", new("192.168.0.0/24"), "192.168.0.1", "7", "office");
            s = s with { Id = db.Save(s) };
            db.Save(s with { Id = 0, Folder = "B" });
            db.Save(s, new Entry(s.Net.First, State.DHCP, "test", Port: "Gi0/1", Extra: Entry.Pack(new() { { "设备类型", "AP" } })));
            var file = Path.Combine(dir.FullName, "all.xlsx");
            AddressExport.Save(file, db);
            var plan = WorkbookImport.Read(file);
            plan.Create(file + ".subnetly");
            using var copy = new Store(file + ".subnetly");
            Assert.Equal(new[] { "A", "B" }, copy.Subnets().Select(n => n.Folder));
            Assert.Equal("7", copy.Subnets()[0].Vlan);
            Assert.Equal(db.Entries(s).Single(), copy.Entries(copy.Subnets()[0]).Single());
            Assert.Empty(copy.Entries(copy.Subnets()[1]));
            Assert.Equal(new[] { "AP", "SW" }, copy.Parameters()[0].Options);
        }
        finally { dir.Delete(true); }
    }
}

public class LocalNetworkTests
{
    [Fact]
    public void ReadsNeighborsWithinInterfaceAndPreservesManualFields()
    {
        string arp = "? (10.0.0.2) at 0:a:bb:cc:d:e on en0\n 10.0.0.3   aa-bb-cc-dd-ee-01 dynamic\n? (10.1.0.2) at 0:1:2:3:4:5";
        var rows = LocalNetwork.Neighbors(arp, new("10.0.0.0/24")).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal("00:0A:BB:CC:0D:0E", rows[0].Mac);
        var old = new Entry(rows[0].Address, State.Reserved, "known", Port: "sw1");
        Assert.Equal(old with { Mac = rows[0].Mac }, new Device(rows[0], "Neighbors").Merge(old));
    }
}
