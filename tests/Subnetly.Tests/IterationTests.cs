namespace Subnetly.Tests;

public class IterationTests : IDisposable
{
    readonly DirectoryInfo dir = Directory.CreateTempSubdirectory();
    string FileAt(string name) => Path.Combine(dir.FullName, name);
    public void Dispose() => dir.Delete(true);

    [Fact]
    public void UpgradeIsExplicitBackedUpAndRejectsFutureVersions()
    {
        var path = FileAt("old.subnetly");
        using (var db = new Store(path, true))
            db.Save(new(0, "A", "Lab", new("10.0.0.0/24")));
        void Execute(string sql)
        {
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False");
            conn.Open();
            using var command = conn.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        Execute("DROP TABLE view_settings; PRAGMA user_version=1");
        var before = File.ReadAllBytes(path);
        Assert.Equal(1, Assert.Throws<FileVersionException>(() => new Store(path)).Version);
        Assert.Equal(before, File.ReadAllBytes(path));
        using (var upgraded = Store.Upgrade(path))
            Assert.Equal("Lab", Assert.Single(upgraded.Subnets()).Name);
        var backup = Assert.Single(dir.GetFiles("*.v1.*.subnetly"));
        Assert.Equal(1, Assert.Throws<FileVersionException>(() => new Store(backup.FullName)).Version);
        using (var reopened = new Store(path)) Assert.Single(reopened.Subnets());
        Execute("PRAGMA user_version=999");
        Assert.Equal(999, Assert.Throws<FileVersionException>(() => Store.Upgrade(path)).Version);
    }

    [Fact]
    public void GlobalLookupIncludesEmptyAddressesAcrossGroups()
    {
        using var db = new Store(FileAt("lookup"), true);
        db.Save(new(0, "A", "all", new("0.0.0.0/0")));
        db.Save(new(0, "B", "one", new("10.0.0.1/32")));
        db.Save(db.Subnets()[1], new Entry(Network.Parse("10.0.0.1"), State.Assigned, "Printer"));
        Assert.Equal(2, db.FindAcross("10.0.0.1").Count());
        Assert.Equal("B", db.FindAcross("print").Single().Subnet.Folder);
    }

    [Fact]
    public void DeleteGroupCascadesOnlyWithinFolderAndUndoesTogether()
    {
        using var db = new Store(FileAt("groups"), true);
        db.Save(new(0, "A", "a", new("10.0.0.0/24")));
        db.Save(new(0, "A", "b", new("10.0.1.0/24")));
        db.Save(new(0, "B", "c", new("10.0.0.0/24")));
        var original = db.Subnets();
        foreach (var subnet in original)
            db.Save(subnet, new Entry(subnet.Net.First, State.Assigned));
        db.Change(() => db.DeleteGroup("A"));
        Assert.Equal("B", Assert.Single(db.Subnets()).Folder);
        foreach (var subnet in original)
            Assert.Equal(subnet.Folder == "B" ? 1 : 0, db.Entries(subnet).Count());
        db.Step(false);
        Assert.Equal(3, db.Subnets().Count);
        Assert.All(original, subnet => Assert.Single(db.Entries(subnet)));
        db.Step(true);
        Assert.Equal("B", Assert.Single(db.Subnets()).Folder);
    }

    [Fact]
    public void RemovingFieldCleansSparseRowsAndCanBeUndone()
    {
        using var db = new Store(FileAt("fields"), true);
        db.Save(new(0, "A", "Lab", new("10.1.0.0/24")));
        var subnet = db.Subnets().Single();
        db.Define(new("Type", ["AP"]));
        var entry = new Entry(subnet.Net.First, Extra: Entry.Pack(new() { { "Type", "AP" } }));
        db.Save(subnet, entry);
        db.Save(subnet, entry with { Address = entry.Address + 1, Host = "printer" });
        db.Change(() => db.UpdateParameters([]));
        Assert.Empty(db.Parameters());
        Assert.Equal("printer", Assert.Single(db.Entries(subnet)).Host);
        db.Step(false);
        Assert.Equal("Type", Assert.Single(db.Parameters()).Name);
        Assert.Equal(entry, db.Entries(subnet).First());
    }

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
    [InlineData("0.10.16.127.128.255", "00:0A:10:7F:80:FF")]
    [InlineData("0.10.16.127.128.256", "0.10.16.127.128.256")]
    [InlineData("123456789012", "12:34:56:78:90:12")]
    public void NumericMac(string value, string expected) => Assert.Equal(expected, MacAddress.Normalize(value));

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
            var path = file + ".subnetly";
            Assert.Equal(path, WorkbookImport.Destination(path + ".subnetly"));
            Assert.Equal(path, WorkbookImport.Destination(file));
            using var copy = new Store(path);
            copy.RenameGroup("A", "Old");
            Assert.Throws<IOException>(() => plan.Create(path));
            Assert.Equal("Old", copy.Subnets()[0].Folder);
            plan.Create(path, replace: true);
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

public class CompatibilityTests
{
    [Fact]
    public void UpgradePreservesOriginalBackupAndCsvKeepsExtendedMetadata()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var source = Path.Combine(dir.FullName, "archive.subnetly");
            using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={source};Pooling=False"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                CREATE TABLE subnets(id INTEGER PRIMARY KEY,folder TEXT,name TEXT,cidr TEXT,gateway TEXT,vlan TEXT,notes TEXT, UNIQUE(folder,cidr));
                CREATE TABLE entries(subnet INTEGER,ip INTEGER,status INTEGER,host TEXT,mac TEXT,description TEXT,PRIMARY KEY(subnet,ip));
                PRAGMA application_id=1397637716;
                INSERT INTO subnets VALUES(1,'A','Office','0.0.0.0/24','','','');
                INSERT INTO entries VALUES(1,3,1,'device','1234.5678.abcd','');
                """;
                cmd.ExecuteNonQuery();
            }
            Assert.Throws<FileVersionException>(() => new Store(source));
            using var db = Store.Upgrade(source);
            var backup = Assert.Single(Directory.GetFiles(dir.FullName, "*.v0.*.subnetly"));
            using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={backup};Pooling=False"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA user_version";
                Assert.Equal(0L, cmd.ExecuteScalar());
                cmd.CommandText = "SELECT mac FROM entries";
                Assert.Equal("1234.5678.abcd", cmd.ExecuteScalar());
            }
            var subnet = Assert.Single(db.Subnets());
            var record = Assert.Single(db.Entries(subnet));
            Assert.Equal("12:34:56:78:AB:CD", record.Mac);
            var updated = record with { Port = "sw1", Extra = Entry.Pack(new() { { "type", "AP" } }) };
            db.Save(subnet, updated);
            db.Import(subnet, [record with { Host = "new" }], true);
            Assert.Equal(updated with { Host = "new" }, Assert.Single(db.Entries(subnet)));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void EmptySubnetRoundTripsWithoutCustomFields()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(dir.FullName, "plain");
            using var db = new Store(path, true);
            db.Save(new(0, "", "", new("1.1.1.1/32")));
            AddressExport.Save(path + ".xlsx", db);
            var plan = WorkbookImport.Read(path + ".xlsx");
            Assert.Empty(plan.Fields);
            Assert.Empty(Assert.Single(plan.Blocks).Entries);
        }
        finally { dir.Delete(true); }
    }
}

public class GroupingTests
{
    [Fact]
    public void SparseSiblingsMergeWithoutLosingBoundaryAddresses()
    {
        Entry[] rows = [new(1), new(257), new(16384), new(20000)];
        var result = WorkbookImport.Aggregate(rows).ToList();
        Assert.Contains(result, r => r.Net.Prefix == 23 && r.Entries.Count == 2);
        Assert.All(result, r => Assert.All(r.Entries, e => Assert.True(r.Net.Contains(e.Address))));
        Assert.Equal(rows.Length, result.Sum(r => r.Entries.Count));
    }
}

public class ParameterEditingTests
{
    [Fact]
    public void RenamingAndReorderingFieldsPreservesAddressValues()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "fields.subnetly"), true);
            var subnet = new Subnet(0, "A", "Office", new("10.0.0.0/24"));
            subnet = subnet with { Id = db.Save(subnet) };
            db.Define(new("Type", ["Phone", "Laptop"]));
            db.Define(new("Tag", []));
            db.Save(subnet, new Entry(subnet.Net.First, State.Assigned, Extra: Entry.Pack(new() { ["Type"] = "Phone" })));
            db.Change(() => db.UpdateParameters([("Tag", new("Tag", [])), ("Type", new("Device", ["Laptop", "Phone"]))]));
            Assert.Equal(new[] { "Tag", "Device" }, db.Parameters().Select(p => p.Name));
            Assert.Equal(new[] { "Laptop", "Phone" }, db.Parameters()[1].Options);
            Assert.Equal("Phone", db.Entries(subnet).Single().Values()["Device"]);
            db.Step(false);
            Assert.Equal("Phone", db.Entries(subnet).Single().Values()["Type"]);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void HideAvailableKeepsGatewayAndFindsOccupiedPages()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "hide.subnetly"), true);
            var subnet = new Subnet(0, "A", "Office", new("10.0.0.0/16"), "10.0.0.1");
            subnet = subnet with { Id = db.Save(subnet) };
            var assigned = new Entry(subnet.Net.Start + 1025, State.Assigned);
            db.Save(subnet, assigned);
            using var vm = new Workspace(db) { Table = false, HideAvailable = true };
            Assert.Equal(new[] { subnet.Net.Start, subnet.Net.First }, vm.Visible().Select(e => e.Address));
            Assert.True(vm.FindNext());
            Assert.Equal(assigned, Assert.Single(vm.Visible()));
            vm.Table = true;
            Assert.Equal(1, vm.Pages);
            Assert.Equal(new[] { subnet.Net.First, assigned.Address }, vm.Visible().Select(e => e.Address));
            db.Import(subnet, Enumerable.Range(2, 255).Select(i => new Entry(subnet.Net.Start + i, State.DHCP)));
            Assert.Equal(2, vm.Pages);
            Assert.Equal(256, vm.Visible().Count());
            Assert.True(vm.FindNext());
            Assert.Equal(assigned, Assert.Single(vm.Visible()));
            vm.Page = 0;
            vm.Filter = State.Assigned;
            Assert.Equal(1, vm.Pages);
            Assert.Equal(assigned, Assert.Single(vm.Visible()));
        }
        finally { dir.Delete(true); }
    }
}

public class GatewayTests
{
    [Fact]
    public async Task RespondingGatewayUsesFreshArpWhenSaved()
    {
        var network = new Network("192.168.1.0/24");
        bool responded = false;
        var devices = await LocalNetwork.CheckKnown([], "192.168.1.1", network,
            (ip, _) => Task.FromResult(responded = ip.ToString() == "192.168.1.1"),
            _ => Task.FromResult(responded ? "? (192.168.1.1) at a:b:c:d:e:f on en0" : ""),
            CancellationToken.None, lookupNames: false);
        Assert.Equal("Active", Assert.Single(devices).Source);
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "gateway.subnetly"), true);
            var s = db.ApplyDevices(new(0, "", "", network, "192.168.1.1"), devices);
            Assert.Equal("0A:0B:0C:0D:0E:0F", Assert.Single(db.Entries(s)).Mac);
        }
        finally { dir.Delete(true); }
    }
}

public class RouteTests
{
    [Fact]
    public async Task VpnRoutesAndSyntheticResponses()
    {
        var text = "192.168.100 10.13.13.1 UGSc utun3\n10.111.241.0/24 dev utun3\n10.0.0.0/8 dev eth0";
        Assert.Equal(new[] { "192.168.100.0/24", "10.111.241.0/24" }, RoutedNetworks.Parse(text, "utun3", "10.13.13.1"));
        var devices = await RoutedNetworks.Check(new("192.168.100.0/24"), default,
            (ip, _) => Task.FromResult(ip.ToString() == "192.168.100.2"));
        Assert.Equal("192.168.100.2", Assert.Single(devices).Entry.IP);
        await Assert.ThrowsAsync<FormatException>(() => RoutedNetworks.Check(new("0.0.0.0/0"), default));
    }
}

public class MacVendorTests
{
    [Theory]
    [InlineData("0000.0cab.cdef", "Cisco Systems, Inc")]
    [InlineData("c8:5c:e2:70:00:01", "SYNERGY SYSTEMS AND SOLUTIONS")]
    [InlineData("8C1F64AFA123", "DATA ELECTRONIC DEVICES, INC")]
    [InlineData("40D8550D7001", "Avant Technologies")]
    public void RegisteredPrefixes(string mac, string expected) => Assert.Equal(expected, MacVendor.Lookup(mac));

    [Fact]
    public void LocalAndGroupAddressesHaveNoVendor()
    {
        Assert.Equal(Texts.T("LocalMac"), MacVendor.Lookup("02:00:0C:00:00:01"));
        Assert.Equal(Texts.T("SpecialMac"), MacVendor.Lookup("FFFFFFFFFFFF"));
        Assert.Equal(Texts.T("InvalidMac"), MacVendor.Lookup("bad"));
    }
}
