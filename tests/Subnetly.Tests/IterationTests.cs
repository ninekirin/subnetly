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
