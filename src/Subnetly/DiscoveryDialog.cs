using Avalonia.Controls;
using Avalonia.Layout;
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

    internal void ShowDiscovery(LocalNetwork[] networks, Func<CancellationToken, Task<string>> readRoutes)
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
                var subnet = target.SelectedIndex < matches.Count ? matches[target.SelectedIndex] :
                    new Subnet(0, T("Discover"), net.Adapter.Name, destination, remote ? "" : net.Gateway, Notes: remote ? "" : $"{T("Dns")}  {net.DnsServers}");
                vm.Data.Change(() => vm.Select(vm.Data.ApplyDevices(subnet, chosen)));
                filterText = "";
                dialog.Close(); Build();
            }
            catch (Exception ex) { Error(dialog, ex); }
        }, true);
        var browse = Btn("Browse", () => { });
        var ping = Btn("Ping", () => { });
        void SelectRange()
        {
            if (routes.SelectedIndex < 0 || adapters.SelectedIndex < 0) return;
            selected.Clear();
            devices.Children.Clear();
            save.IsEnabled = false;
            target.ItemsSource = null;
            var n = networks[adapters.SelectedIndex];
            remote = routes.SelectedIndex != 0;
            range.IsVisible = routes.SelectedIndex == routes.ItemCount - 1;
            browse.IsVisible = destinationPanel.IsVisible = save.IsVisible = false;
            ping.IsEnabled = false;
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
            ping.IsEnabled = true;
            destination = ranges[0];
            var single = ranges.Length == 1 && (!remote || destination.Prefix >= 24);
            notice.Text = T(single ? "PingScope" : "MultipleScope");
            if (!single) return;
            browse.IsVisible = destinationPanel.IsVisible = save.IsVisible = true;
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
            if (!token.IsCancellationRequested && range.IsEnabled) UpdateRoutes(true);
        };
        void Enable(bool enabled) =>
            routes.IsEnabled = range.IsEnabled = adapters.IsEnabled = browse.IsEnabled = ping.IsEnabled = enabled;
        ping.Click += async (_, _) =>
        {
            var token = stop.Token;
            Enable(false);
            selected.Clear();
            save.IsEnabled = false;
            devices.Children.Clear();
            var status = Label(T("Looking"));
            devices.Children.Add(status);
            try
            {
                int total = 0, up = 0;
                var gateway = remote ? "" : networks[adapters.SelectedIndex].Gateway;
                await foreach (var replies in vm.Data.CheckRegistered(vm.Data.Subnets(), ranges, Echo, token, gateway))
                {
                    foreach (var (entry, replied) in replies)
                    {
                        total++;
                        if (replied) up++;
                        devices.Children.Add(Label($"{entry.IP}     {T(replied ? "Online" : "NoReply")}     {entry.Host}"));
                    }
                    status.Text = string.Format(T("PingResult"), up, total);
                }
                if (total == 0) status.Text = T("NoRegistered");
            }
            catch (Exception ex) { if (!token.IsCancellationRequested) Error(dialog, ex); }
            finally { Enable(true); }
        };
        browse.Click += async (_, _) =>
        {
            SelectRange();
            if (!browse.IsEnabled || !browse.IsVisible) return;
            var token = stop.Token;
            Enable(false);
            devices.Children.Clear(); selected.Clear();
            devices.Children.Add(Label(T("Looking")));
            try
            {
                var result = remote ? (Devices: await RoutedNetworks.Check(destination, token), Bonjour: true)
                    : await networks[adapters.SelectedIndex].Discover(token);
                if (token.IsCancellationRequested) return;
                devices.Children.Clear();
                if (result.Devices.Count == 0) devices.Children.Add(Label(T("NoHits")));
                if (!result.Bonjour) devices.Children.Add(Label(T("BonjourOff")));
                foreach (var device in result.Devices)
                {
                    var e = device.Entry;
                    var router = e.IP == networks[adapters.SelectedIndex].Gateway && device.Source != "Gateway" ? T("Gateway") : "";
                    var check = new CheckBox
                    {
                        Content = Label($"{e.IP}     {e.Mac}     {e.Host}    {router}  {T(device.Source)}"),
                        IsChecked = device.Source is "Active" or "Bonjour" or "Local"
                    };
                    var hint = string.Join("\n", new[] { MacVendor.Lookup(e.Mac), device.Service }.Where(t => t != ""));
                    if (hint.Length > 0) ToolTip.SetTip(check, hint);
                    selected.Add((check, device)); devices.Children.Add(check);
                }
                save.IsEnabled = selected.Count > 0;
            }
            catch (Exception ex) { if (!token.IsCancellationRequested) Error(dialog, ex); }
            finally { Enable(true); }
        };
        adapters.SelectionChanged += (_, _) => { if (adapters.SelectedIndex >= 0) UpdateRoutes(); };
        UpdateRoutes();
        panel.Children.Add(Flow(browse, ping, save, Btn("Close", dialog.Close)));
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
