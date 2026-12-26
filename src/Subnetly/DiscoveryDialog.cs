using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Threading;
using static Subnetly.Texts;
namespace Subnetly;

public partial class MainWindow
{
    void Discover()
    {
        LocalNetwork[] networks;
        try { networks = LocalNetwork.Connected().ToArray(); }
        catch (Exception e) { Error(this, e); return; }
        if (networks.Length == 0)
        {
            _ = Dialog("Discover", Label(T("NoNetwork"))).ShowDialog(this);
            return;
        }
        ShowDiscovery(networks, RoutedNetworks.Read);
    }

    internal static Network[] CustomRanges(string input)
    {
        var ranges = input.Split(',', StringSplitOptions.TrimEntries).Select(value => new Network(value))
            .DistinctBy(n => (n.Start, n.Prefix)).ToArray();
        if (ranges.Any(n => !RoutedNetworks.IsPrivate(n))) throw new FormatException();
        return ranges;
    }

    sealed class DiscoveryProgress(Action<PingProgress> update) : IProgress<PingProgress>
    {
        public PingProgress Latest { get; private set; }
        public void Report(PingProgress progress)
        {
            Latest = progress;
            Dispatcher.UIThread.Post(() => update(progress));
        }
    }

    internal void ShowDiscovery(LocalNetwork[] networks, Func<CancellationToken, Task<string>> readRoutes,
        Func<Network, CancellationToken, IProgress<PingProgress>, Task<(List<Device> Devices, bool Bonjour)>>? localDiscovery = null,
        Func<LocalNetwork, CancellationToken, Task<string>>? readCache = null)
    {
        var adapters = new ComboBox
        {
            ItemsSource = networks.Select(n => $"{n.Adapter.Name}    {n.Address}/{n.Net.Prefix}").ToArray(),
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var info = new Grid { ColumnDefinitions = new("*,*,1.5*"), ColumnSpacing = 16 };
        void Fact(int index, string key, string value)
        {
            var label = Label(T(key), 12);
            label.Opacity = .72;
            var item = Stack(label, new SelectableTextBlock
            {
                Text = value.Length == 0 ? "—" : value,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            });
            item.Spacing = 4;
            Grid.SetColumn(item, index);
            info.Children.Add(item);
        }
        var devices = Stack();
        var target = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var routes = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var range = new TextBox { Watermark = T("RouteHint"), IsVisible = false };
        var notice = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 13 };
        var destinationPanel = Stack(Label(T("Target")), target);
        var panel = Stack(Label(T("Adapter")), adapters, Box(info), Label(T("Routes")), routes, range, notice, destinationPanel);
        var destination = networks[0].Net;
        Network[] ranges = [];
        bool remote = false;
        string routing = "";
        var dialog = Dialog("Discover", panel, 700);
        var stop = new CancellationTokenSource();
        dialog.Closed += (_, _) => { stop.Cancel(); stop.Dispose(); };
        var selected = new List<(CheckBox Box, Device Device)>();
        List<Subnet> matches = [];
        var save = Btn("AddSelected", () =>
        {
            try
            {
                var net = networks[adapters.SelectedIndex];
                var chosen = selected.Where(p => p.Box.IsChecked == true).Select(p => p.Device).ToList();
                if (chosen.Count == 0) return;
                if (target.SelectedIndex < 0) return;
                var gateway = !remote && net.Gateway.Length > 0 && destination.Contains(Network.Parse(net.Gateway))
                    ? net.Gateway : "";
                var subnet = target.SelectedIndex < matches.Count ? matches[target.SelectedIndex] :
                    new Subnet(0, T("Discover"), net.Adapter.Name, destination, gateway, Notes: remote ? "" : $"{T("Dns")}  {net.DnsServers}");
                vm.Data.Change(() => vm.Select(vm.Data.ApplyDevices(subnet, chosen)));
                filterText = "";
                dialog.Close(); Build();
            }
            catch (Exception ex) { Error(dialog, ex); }
        }, true);
        var browse = Btn("Browse", () => { });
        CancellationTokenSource? current = null;
        var cancel = Btn("Cancel", () => current?.Cancel());
        cancel.IsVisible = false;
        var status = Label("");
        var progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 5 };
        var feedback = Stack(status, progress);
        feedback.IsVisible = false;
        const string arpCommand = "/usr/sbin/arp -an | /usr/bin/pbcopy";
        var missing = new Dictionary<long, Action<string>>();
        var arpHint = new TextBlock { FontSize = 13, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var copy = Btn("CopyArpCommand", () => { });
        ToolTip.SetTip(copy, arpCommand);
        var paste = Btn("PasteArp", () => { });
        var arpPanel = Stack(arpHint, Flow(copy, paste));
        arpPanel.IsVisible = false;
        int generation = 0;
        void ResetResults()
        {
            generation++;
            arpPanel.IsVisible = false;
            missing.Clear();
            selected.Clear();
            devices.Children.Clear();
            save.IsEnabled = false;
        }
        void TrackMissing(long ip, Action<string> fill)
        {
            if (OperatingSystem.IsMacOS() && LocalNetwork.InterfaceFor(networks, networks[adapters.SelectedIndex], ip) != null)
                missing[ip] = fill;
        }
        async Task TransferArp(bool copying)
        {
            int scan = generation;
            if (current != null || missing.Count == 0) return;
            try
            {
                var clipboard = dialog.Clipboard ?? throw new InvalidOperationException();
                if (copying)
                {
                    await clipboard.SetTextAsync(arpCommand);
                    if (scan == generation && !stop.IsCancellationRequested) arpHint.Text = T("RunArp");
                    return;
                }
                var text = await clipboard.TryGetTextAsync();
                if (scan != generation || stop.IsCancellationRequested) return;
                var found = LocalNetwork.MatchArp(text ?? "", networks, networks[adapters.SelectedIndex], missing.Keys);
                foreach (var (ip, mac) in found)
                    if (missing.Remove(ip, out var fill)) fill(mac);
                arpHint.Text = found.Count == 0 ? T("NoArpMatches") : string.Format(T("ArpFilled"), found.Count);
                copy.IsVisible = paste.IsVisible = missing.Count > 0;
            }
            catch (Exception ex)
            {
                if (scan == generation && !stop.IsCancellationRequested) Error(dialog, ex);
            }
        }
        copy.Click += async (_, _) => await TransferArp(true);
        paste.Click += async (_, _) => await TransferArp(false);
        void SelectRange()
        {
            if (routes.SelectedIndex < 0 || adapters.SelectedIndex < 0) return;
            ResetResults();
            target.ItemsSource = null;
            var n = networks[adapters.SelectedIndex];
            remote = routes.SelectedIndex != 0;
            range.IsVisible = routes.SelectedIndex == routes.ItemCount - 1;
            feedback.IsVisible = destinationPanel.IsVisible = save.IsVisible = false;
            browse.IsEnabled = false;
            try
            {
                ranges = range.IsVisible ? CustomRanges(Value(range)) :
                    remote ? [new Network((string)routes.SelectedItem!)] : [n.Net];
            }
            catch (FormatException)
            {
                notice.Text = T(Value(range) == "" ? "CustomHint" : "InvalidRoutes");
                return;
            }
            browse.IsEnabled = true;
            destination = ranges[0];
            var fullRange = RoutedNetworks.SupportsInventory(destination);
            var single = ranges.Length == 1 && (!remote || fullRange);
            if (single && n.Net.Contains(destination.First) && n.Net.Contains(destination.Last)) remote = false;
            notice.Text = T(!single ? "MultipleScope" : !fullRange ? "KnownScope" : remote ? "RemoteScope" : "PingScope");
            if (!single) return;
            destinationPanel.IsVisible = save.IsVisible = true;
            matches = vm.Data.Subnets().Where(s => s.Net.ToString() == destination.ToString()).ToList();
            var labels = matches.Select(s => $"{s.Folder}    {s.Name}  {s.Net}").ToList();
            if (!matches.Any(s => s.Folder == T("Discover"))) labels.Add(T("Add"));
            target.ItemsSource = labels;
            target.SelectedIndex = Math.Max(0, matches.FindIndex(s => s.Id == vm.Current?.Id));
        }
        void UpdateRoutes(bool keepSelection = false)
        {
            var n = networks[adapters.SelectedIndex];
            info.Children.Clear();
            Fact(0, "Mask", Network.Ip(n.Net.Mask));
            Fact(1, "Gateway", n.Gateway);
            Fact(2, "Dns", n.DnsServers);
            var prior = keepSelection ? routes.SelectedItem as string : null;
            var items = RoutedNetworks.Parse(routing, n.Adapter.Name, n.Address.ToString())
                .Where(value => value != n.Net.ToString()).Distinct().Prepend(T("Local")).Append(T("Custom")).ToArray();
            routes.ItemsSource = items;
            routes.SelectedIndex = Math.Max(0, Array.IndexOf(items, prior));
            SelectRange();
        }
        routes.SelectionChanged += (_, _) => SelectRange();
        range.TextChanging += (_, _) => { if (range.IsVisible) SelectRange(); };
        dialog.Opened += async (_, _) =>
        {
            var token = stop.Token;
            routing = await readRoutes(token);
            if (!token.IsCancellationRequested && !feedback.IsVisible) UpdateRoutes(true);
        };
        void Enable(bool enabled)
        {
            routes.IsEnabled = range.IsEnabled = adapters.IsEnabled = target.IsEnabled = enabled;
            browse.IsVisible = enabled;
            cancel.IsVisible = !enabled;
        }
        void CacheUnavailable()
        {
            if (OperatingSystem.IsMacOS()) return;
            if (!devices.Children.OfType<TextBlock>().Any(t => t.Text == T("ArpUnavailable")))
                devices.Children.Add(Label(T("ArpUnavailable")));
        }
        async Task CheckRegistered(CancellationToken token)
        {
            int total = 0, up = 0;
            var macCells = new Dictionary<long, TextBlock>();
            await foreach (var replies in vm.Data.CheckRegistered(vm.Data.Subnets(), ranges, Echo, token))
            {
                foreach (var (entry, replied) in replies)
                {
                    if (total++ == 0) devices.Children.Add(DeviceRow(true, T("IP"), T("Mac"), T("Host"), T("Status")));
                    var row = DeviceRow(false, entry.IP, "", entry.Host, T(replied ? "Active" : "NoReply"));
                    if (replied)
                    {
                        up++;
                        macCells[entry.Address] = (TextBlock)row.Children[1];
                    }
                    devices.Children.Add(row);
                }
                status.Text = string.Format(T("PingResult"), up, total);
            }
            var macs = await LocalNetwork.BatchMacs(networks, networks[adapters.SelectedIndex], macCells.Keys,
                token, CacheUnavailable, readCache);
            token.ThrowIfCancellationRequested();
            foreach (var (ip, cell) in macCells)
            {
                if (macs.TryGetValue(ip, out var mac)) cell.Text = mac;
                else TrackMissing(ip, value => cell.Text = value);
            }
            if (total == 0) status.Text = T("NoRegistered");
            progress.IsVisible = false;
        }
        static Grid DeviceRow(bool header, params string[] values)
        {
            var row = new Grid { ColumnDefinitions = new("120,154,*,130"), ColumnSpacing = 8 };
            foreach (var value in values)
            {
                var cell = Label(value, 13, header);
                Grid.SetColumn(cell, row.Children.Count);
                row.Children.Add(cell);
            }
            return row;
        }
        void UpdateSave() => save.IsEnabled = selected.Any(p => p.Box.IsChecked == true);
        void ShowDevice(Device device)
        {
            var e = device.Entry;
            var router = !remote && e.IP == networks[adapters.SelectedIndex].Gateway && device.Source != "Gateway" ? T("Gateway") : "";
            var row = DeviceRow(false, e.IP, e.Mac, e.Host, $"{router}  {T(device.Source)}".Trim());
            var check = new CheckBox
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsChecked = device.Source is "Active" or "Bonjour" or "Local"
            };
            void UpdateHint(string mac)
            {
                var hint = string.Join("\n", new[] { e.Host, MacVendor.Lookup(mac), device.Service }.Where(t => t != ""));
                if (hint.Length > 0) ToolTip.SetTip(check, hint);
            }
            UpdateHint(e.Mac);
            check.IsCheckedChanged += (_, _) => UpdateSave();
            int index = selected.Count;
            selected.Add((check, device));
            if (e.Mac == "") TrackMissing(e.Address, mac =>
            {
                selected[index] = (check, device with { Entry = e with { Mac = mac } });
                ((TextBlock)row.Children[1]).Text = mac;
                UpdateHint(mac);
            });
            devices.Children.Add(check);
        }
        browse.Click += async (_, _) =>
        {
            if (current != null || !browse.IsEnabled) return;
            using var request = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            current = request;
            var token = request.Token;
            Enable(false);
            ResetResults();
            status.Text = T("Looking");
            progress.Value = 0;
            feedback.IsVisible = progress.IsVisible = progress.IsIndeterminate = true;
            void UpdateProgress(PingProgress p, bool done = false)
            {
                if (current != request || token.IsCancellationRequested) return;
                progress.IsIndeterminate = false;
                progress.Maximum = Math.Max(1, p.Total);
                progress.Value = p.Completed;
                status.Text = string.Format(T("PingProgress"), p.Completed, p.Total, p.Replied);
                if (!done && p.Completed == p.Total) status.Text += $"    {T("Resolving")}";
            }
            var reporter = new DiscoveryProgress(p => UpdateProgress(p));
            try
            {
                if (!destinationPanel.IsVisible)
                {
                    await CheckRegistered(token);
                    return;
                }
                var local = networks[adapters.SelectedIndex];
                IEnumerable<long> Registered() => vm.Data.Registered(vm.Data.Subnets(), ranges, token).Select(e => e.Address);
                var result = remote ? (Devices: await RoutedNetworks.Check(destination, token, progress: reporter), Bonjour: true)
                    : localDiscovery != null ? await localDiscovery(destination, token, reporter)
                    : await local.Discover(token, reporter, destination, RoutedNetworks.SupportsInventory(destination) ? [] : Registered(), CacheUnavailable);
                if (remote)
                {
                    var macs = await LocalNetwork.BatchMacs(networks, local, result.Devices.Select(d => d.Entry.Address),
                        token, CacheUnavailable, readCache);
                    for (int i = 0; i < result.Devices.Count; i++)
                    {
                        var device = result.Devices[i];
                        if (macs.TryGetValue(device.Entry.Address, out var mac))
                            result.Devices[i] = device with { Entry = device.Entry with { Mac = mac } };
                    }
                }
                token.ThrowIfCancellationRequested();
                UpdateProgress(reporter.Latest, true);
                if (result.Devices.Count == 0) devices.Children.Add(Label(T("NoHits")));
                if (!result.Bonjour) devices.Children.Add(Label(T("BonjourOff")));
                if (result.Devices.Count > 0)
                {
                    var header = DeviceRow(true, T("IP"), T("Mac"), T("Host"), T("Status"));
                    header.Margin = new(28, 4, 0, 0);
                    devices.Children.Add(header);
                }
                foreach (var device in result.Devices) ShowDevice(device);
                UpdateSave();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                status.Text = T("DiscoveryCancelled");
                progress.IsVisible = false;
            }
            catch (Exception ex)
            {
                feedback.IsVisible = false;
                if (!token.IsCancellationRequested) Error(dialog, ex);
            }
            finally
            {
                current = null;
                Enable(true);
                if (missing.Count > 0 && !token.IsCancellationRequested && feedback.IsVisible)
                {
                    arpHint.Text = T("ArpMissing");
                    arpPanel.IsVisible = copy.IsVisible = paste.IsVisible = true;
                }
            }
        };
        adapters.SelectionChanged += (_, _) => { if (adapters.SelectedIndex >= 0) UpdateRoutes(); };
        UpdateRoutes();
        panel.Children.Add(Flow(browse, cancel, save, Btn("Close", dialog.Close)));
        panel.Children.Add(feedback);
        panel.Children.Add(arpPanel);
        panel.Children.Add(new ScrollViewer { Content = devices, MaxHeight = 320 });
        _ = dialog.ShowDialog(this);
    }
}

public sealed partial class Store
{
    public Subnet ApplyDevices(Subnet s, IEnumerable<Device> devices)
    {
        using var tx = db.BeginTransaction();
        if (s.Id == 0) s = s with { Id = Save(s) };
        foreach (var device in devices)
        {
            long ip = device.Entry.Address;
            Save(s, device.Merge(Entries(s, ip, ip).FirstOrDefault()));
        }
        tx.Commit();
        return s;
    }
}
