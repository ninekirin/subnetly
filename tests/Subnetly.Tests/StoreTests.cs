namespace Subnetly.Tests;

public class StoreTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory().FullName;
    string FileName => Path.Combine(dir, "data.subnetly");
    readonly Subnet subnet = new(0, "A", "Office", new("0.0.0.0/24"), "0.0.0.1");
    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void SaveAsSwitchesToIndependentCopy()
    {
        using var db = new Store(FileName, true);
        db.Save(subnet);
        Assert.Throws<IOException>(() => db.SaveAs(FileName));
        var path = FileName + ".copy";
        File.WriteAllText(path, "old");
        using var copy = db.SaveAs(path);
        copy.Save(Assert.Single(copy.Subnets()), new Entry(3, State.Assigned));
        Assert.Empty(db.Entries(Assert.Single(db.Subnets())));
        Assert.Single(copy.Entries(copy.Subnets()[0]));
    }

    [Fact]
    public void TableSettingsBelongToTheFileAndSurviveUndo()
    {
        using (var db = new Store(FileName, true))
        {
            db.Change(() => db.Save(subnet));
            db.View.Widths["standard:Host"] = 201;
            db.View.Pinned.Clear();
            db.View.Pinned.Add("custom:Type");
            db.View.HideAvailable = true;
            db.SaveView();
            db.Step(false);
        }
        using var reopened = new Workspace(new Store(FileName));
        Assert.True(reopened.HideAvailable);
        Assert.Equal(201, reopened.Data.View.Widths["standard:Host"]);
        Assert.Equal("custom:Type", Assert.Single(reopened.Data.View.Pinned));
        using var other = new Workspace(new Store(FileName + ".other", true));
        Assert.False(other.HideAvailable);
        Assert.Empty(other.Data.View.Widths);
        Assert.Equal("standard:IP", Assert.Single(other.Data.View.Pinned));
    }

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
