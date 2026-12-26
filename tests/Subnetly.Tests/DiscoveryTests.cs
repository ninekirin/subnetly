using System.Net;
using System.Net.NetworkInformation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Subnetly.Tests;

public class DiscoveryTests
{
    sealed class Adapter : NetworkInterface
    {
        public override string Name => "utun3";
    }

    sealed class Reports : IProgress<PingProgress>
    {
        internal readonly List<PingProgress> Items = [];
        public void Report(PingProgress value) => Items.Add(value);
    }

    [Fact]
    public void DarwinRouteMessagesRespectInterfaceAndVariableLengthFields()
    {
        var bytes = new byte[128];
        bytes[0] = 128;
        bytes[2] = 5;
        bytes[12] = 3;
        new byte[] { 16, 2, 0, 0, 10, 0, 0, 1 }.CopyTo(bytes, 92);
        new byte[] { 20, 18, 7, 0, 6, 3, 6, 0, 101, 110, 48, 0, 1, 2, 3, 4, 5 }.CopyTo(bytes, 108);
        var wrong = bytes.ToArray();
        wrong[110] = 4;
        var rows = LocalNetwork.Neighbors(MacArp.Parse([.. wrong, .. bytes], 7), new("10.0.0.0/24"));
        var entry = Assert.Single(rows);
        Assert.Equal("10.0.0.1", entry.IP);
        Assert.Equal("00:01:02:03:04:05", entry.Mac);
        Assert.Empty(MacArp.Parse(bytes.AsSpan(0, 127), 7));
        bytes[113] = 20;
        Assert.Empty(MacArp.Parse(bytes, 7));
        bytes[0] = 0;
        Assert.Empty(MacArp.Parse(bytes, 7));
    }

    [Fact]
    public async Task RedactedCacheReportsMissingMacAndRetriesKeepEarlierResults()
    {
        var net = new Network("10.0.0.0/24");
        var link = new LocalNetwork(new Adapter(), IPAddress.Parse("10.0.0.5"), net, "", "");
        var hidden = "? (10.0.0.1) at 2:0:0:0:0:0 on en0";
        int failures = 0, reads = 0;
        var empty = await LocalNetwork.BatchMacs([link], link, [net.First], default,
            () => failures++, (_, _) => Task.FromResult(hidden));
        Assert.Empty(empty);
        Assert.Equal(1, failures);
        var rows = await LocalNetwork.BatchMacs([link], link, [net.First, net.First + 1], default,
            () => failures++, (_, _) => Task.FromResult(++reads == 1
                ? "? (10.0.0.1) at 0:1:2:3:4:5 on en0" : hidden));
        Assert.Equal("00:01:02:03:04:05", Assert.Single(rows).Value);
        Assert.Equal(1, failures);
    }

    [Fact]
    public void ManualArpMatchesOnlyMissingDirectAddressesOnTheRightLink()
    {
        var link = new LocalNetwork(new Adapter(), IPAddress.Parse("10.0.0.5"), new("10.0.0.0/24"), "", "");
        var rows = LocalNetwork.MatchArp("""
            router (10.0.0.1) at 0:1:ab:2:3:4 on utun3 ifscope [ethernet]
            ? (10.0.0.1) at 0:1:ab:2:3:5 on en1
            ? (10.0.0.2) at 0:1:ab:2:3:6 on utun3
            ? (10.0.0.3) at 0:1:ab:2:3:7 on utun3
            ? (10.0.0.3) at 0:1:ab:2:3:8 on utun3
            ? (10.0.0.4) at (incomplete) on utun3
            ? (10.0.0.5) at 2:0:0:0:0:0 on utun3
            ? (192.168.100.1) at 0:1:ab:2:3:9 on utun3
            """, [link], link, [link.Net.First, link.Net.First + 2, link.Net.First + 3, link.Net.First + 4, Network.Parse("192.168.100.1")]);
        var result = Assert.Single(rows);
        Assert.Equal(link.Net.First, result.Key);
        Assert.Equal("00:01:AB:02:03:04", result.Value);
    }

    [AvaloniaFact]
    public async Task PastedArpUpdatesDiscoveryRowsAndSavesOnlyOnRequest()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "arp.subnetly"), true);
            var window = new MainWindow(new Workspace(db));
            window.Show();
            try
            {
                window.ShowDiscovery([new(new Adapter(), IPAddress.Parse("10.0.0.5"), new("10.0.0.0/29"), "10.0.0.1", "")],
                    _ => Task.FromResult(""), (net, _, progress) =>
                    {
                        progress.Report(new(6, 6, 2));
                        return Task.FromResult((new List<Device> {
                            new(new(net.First, State.Assigned, "router"), "Active"),
                            new(new(net.Last, State.Assigned, Mac: "02:00:00:00:00:06"), "Active") }, true));
                    });
                var dialog = window.OwnedWindows.Single();
                var controls = dialog.GetLogicalDescendants();
                Button Find(string key) => controls.OfType<Button>().Single(b => Equals(b.Content, Texts.T(key)));
                void Click(string key) => Find(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Click("Browse");
                Assert.True(Find("PasteArp").IsEffectivelyVisible);
                Click("CopyArpCommand");
                Assert.Equal("/usr/sbin/arp -an | /usr/bin/pbcopy", await dialog.Clipboard!.TryGetTextAsync());
                Click("PasteArp");
                Assert.Contains(controls.OfType<TextBlock>(), b => b.Text == Texts.T("NoArpMatches"));
                await dialog.Clipboard!.SetTextAsync("? (10.0.0.1) at 0:1:ab:2:3:4 on utun3\n? (10.0.0.6) at 0:1:ab:2:3:5 on utun3");
                Click("PasteArp");
                Assert.False(Find("PasteArp").IsVisible);
                Assert.Contains(controls.OfType<TextBlock>(), b => b.Text == "00:01:AB:02:03:04");
                Assert.Empty(db.Subnets());
                Click("AddSelected");
                var entries = db.Entries(Assert.Single(db.Subnets())).OrderBy(e => e.Address).ToArray();
                Assert.Equal("router", entries[0].Host);
                Assert.Equal(["00:01:AB:02:03:04", "02:00:00:00:00:06"], entries.Select(e => e.Mac));
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task LocalInventoryChecksEveryHostBeforeReadingArp()
    {
        var reports = new Reports();
        var net = new Network("192.168.1.0/29");
        var known = new Dictionary<long, Device>
        {
            [net.First + 1] = new(new(net.First + 1, State.Assigned, "printer"), "Bonjour", "print")
        };
        var calls = new System.Collections.Concurrent.ConcurrentBag<string>();
        int completedAtRead = -1;
        var result = await LocalNetwork.CheckKnown(known, "192.168.1.1", net,
            (ip, _) =>
            {
                calls.Add(ip.ToString());
                return Task.FromResult(ip.ToString() is "192.168.1.1" or "192.168.1.2" or "192.168.1.6");
            },
            _ =>
            {
                completedAtRead = calls.Count;
                return Task.FromResult("? (192.168.1.6) at a:b:c:d:e:f on en0\n192.168.1.4 02-00-00-00-00-04 dynamic");
            }, default, lookupNames: false, includeRange: true, progress: reports);
        Assert.Equal(Enumerable.Range(1, 6).Select(i => $"192.168.1.{i}"), calls.Order());
        Assert.Equal(6, completedAtRead);
        Assert.Equal(Enumerable.Range(0, 7), reports.Items.Select(p => p.Completed));
        Assert.Equal(new PingProgress(6, 6, 3), reports.Items.Last());
        Assert.Equal(["Active", "Active", "Neighbors", "Active"], result.Select(d => d.Source));
        Assert.Equal("printer", result[1].Entry.Host);
        Assert.Equal("print", result[1].Service);
        Assert.Equal("0A:0B:0C:0D:0E:0F", result.Last().Entry.Mac);
    }

    [Theory]
    [InlineData("10.0.0.0/31", 2)]
    [InlineData("10.0.0.1/32", 1)]
    public async Task PointToPointAndHostRangesIncludeEndpoints(string cidr, int count)
    {
        var net = new Network(cidr);
        var result = await RoutedNetworks.Check(net, default, (_, _) => Task.FromResult(true));
        Assert.Equal(count, result.Count);
        Assert.Equal(net.Start, result.First().Entry.Address);
        Assert.Equal(net.End, result.Last().Entry.Address);
        Assert.All(result, d => Assert.Empty(d.Entry.Mac));
    }

    [Fact]
    public async Task LargeNetworksKeepRegisteredAndKnownAddressesWithoutEnumeratingTheRange()
    {
        var reports = new Reports();
        var result = await LocalNetwork.CheckKnown([], "10.0.0.1", new("10.0.0.0/8"),
            (_, _) => Task.FromResult(true), _ => Task.FromResult(""), default, lookupNames: false,
            progress: reports, registered: [Network.Parse("10.0.0.1"), Network.Parse("10.5.5.1"), Network.Parse("192.168.1.1")]);
        Assert.Equal(["10.0.0.1", "10.5.5.1"], result.Select(d => d.Entry.IP));
        Assert.Equal(new PingProgress(2, 2, 2), reports.Items.Last());
    }

    [AvaloniaFact]
    public async Task CombinedDiscoveryShowsProgressCanCancelAndOnlySavesOnRequest()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "scan.subnetly"), true);
            var window = new MainWindow(new Workspace(db));
            window.Show();
            try
            {
                int attempts = 0;
                var pending = new TaskCompletionSource();
                window.ShowDiscovery([new(new Adapter(), IPAddress.Parse("10.0.0.5"), new("10.0.0.0/29"), "10.0.0.1", "")],
                    _ => Task.FromResult(""), async (net, token, progress) =>
                    {
                        progress.Report(new(2, 6, 1));
                        if (++attempts == 1) await pending.Task.WaitAsync(token);
                        progress.Report(new(6, 6, 1));
                        return ([new Device(new(net.Last, State.Assigned, Mac: "02:00:00:00:00:06"), "Active")], true);
                    });
                var dialog = window.OwnedWindows.Single();
                var controls = dialog.GetLogicalDescendants();
                Button Find(string key) => controls.OfType<Button>().Single(b => Equals(b.Content, Texts.T(key)));
                void Click(string key) => Find(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var progress = controls.OfType<ProgressBar>().Single();
                Click("Browse");
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
                Assert.Equal(2, progress.Value);
                Assert.Equal(6, progress.Maximum);
                Assert.True(Find("Cancel").IsVisible);
                Click("Cancel");
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
                Assert.True(Find("Browse").IsVisible);
                Assert.False(Find("AddSelected").IsEnabled);
                Assert.Contains(controls.OfType<TextBlock>(), t => t.Text == Texts.T("DiscoveryCancelled"));
                Click("Browse");
                Assert.Equal(6, progress.Value);
                Assert.Contains(controls.OfType<TextBlock>(), t => t.Text == "02:00:00:00:00:06");
                var check = controls.OfType<CheckBox>().Single();
                check.IsChecked = false;
                Assert.False(Find("AddSelected").IsEnabled);
                check.IsChecked = true;
                Assert.True(Find("AddSelected").IsEnabled);
                Assert.Empty(db.Subnets());
                Click("AddSelected");
                Assert.Equal("02:00:00:00:00:06", Assert.Single(db.Entries(Assert.Single(db.Subnets()))).Mac);
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task BatchReadsDelayedMacOnlyForMatchingLocalReplies()
    {
        var link = new LocalNetwork(new Adapter(), IPAddress.Parse("10.0.0.5"), new("10.0.0.0/24"), "10.0.0.1", "");
        int reads = 0;
        long gateway = Network.Parse("10.0.0.1");
        var macs = await LocalNetwork.BatchMacs([link], link, [gateway, Network.Parse("192.168.100.1")],
            default, () => Assert.Fail("Unexpected failure"), (_, _) => Task.FromResult(++reads == 1
                ? "? (10.0.0.1) at (incomplete) on en0 ifscope [ethernet]"
                : "? (10.0.0.1) at 0:1:ab:2:3:4 on en0 ifscope [ethernet]\n? (10.0.0.2) at a:b:c:d:e:f on en0"));
        Assert.Equal(2, reads);
        Assert.Equal(gateway, Assert.Single(macs).Key);
        Assert.Equal("00:01:AB:02:03:04", macs[gateway]);
    }

    [Fact]
    public async Task CacheErrorsPreservePingRepliesAndReportFailure()
    {
        bool failed = false;
        var result = await LocalNetwork.CheckKnown([], "10.0.0.1", new("10.0.0.0/24"),
            (_, _) => Task.FromResult(true), _ => throw new IOException(), default, lookupNames: false,
            cacheUnavailable: () => failed = true);
        Assert.True(failed);
        Assert.Equal("Active", Assert.Single(result).Source);
        Assert.Empty(result[0].Entry.Mac);
    }

    [AvaloniaFact]
    public void OnlyCustomShowsInputAndPingVisitsRegisteredAddressesOnce()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "demo.subnetly"), true);
            db.Save(new(0, "one", "", new("10.0.0.0/24"), "10.0.0.1"));
            db.Save(new(0, "two", "", new("192.168.100.0/24"), "192.168.100.1"));
            db.Save(new(0, "three", "", new("10.111.241.0/24"), "10.111.241.1"));
            var calls = new List<string>();
            var window = new MainWindow(new Workspace(db))
            {
                Echo = (address, _) => { calls.Add(address.ToString()); return Task.FromResult(true); }
            };
            window.Show();
            try
            {
                window.ShowDiscovery([new(new Adapter(), IPAddress.Parse("10.0.0.5"), new("10.0.0.0/24"), "10.0.0.1", "10.0.0.2")],
                    _ => Task.FromResult("192.168.100.0/24 dev utun3"),
                    readCache: (_, _) => Task.FromResult("? (10.0.0.1) at 0:1:ab:2:3:4 on utun3"));
                var dialog = window.OwnedWindows.Single();
                var controls = dialog.GetLogicalDescendants();
                var combo = controls.OfType<ComboBox>().Single(c => c.Items.Contains(Texts.T("Custom")));
                var input = controls.OfType<TextBox>().Single();
                var browse = controls.OfType<Button>().Single(b => Equals(b.Content, Texts.T("Browse")));
                Assert.False(input.IsVisible);
                combo.SelectedIndex = 1;
                Assert.Equal("192.168.100.0/24", combo.SelectedItem);
                Assert.False(input.IsVisible);
                combo.SelectedIndex = 2;
                Assert.True(input.IsVisible);
                input.Text = "10.111.241.0/24, invalid";
                Assert.False(browse.IsEnabled);
                input.Text = "10.111.241.0/24, 192.168.100.0/24, 10.111.241.3/24";
                Assert.True(browse.IsEnabled);
                Assert.Empty(calls);
                browse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(["10.111.241.1", "192.168.100.1"], calls.Order().ToArray());
                input.Text = "10.0.0.0/24, 192.168.100.0/24";
                browse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Single(controls.OfType<TextBlock>(), t => t.Text == "00:01:AB:02:03:04");
                Assert.Contains(controls.OfType<TextBlock>(), t => t.Text == Texts.T("Mac"));
                combo.SelectedIndex = 0;
                Assert.False(input.IsVisible);
                Assert.False(db.CanUndo);
                dialog.Close();
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }
}
