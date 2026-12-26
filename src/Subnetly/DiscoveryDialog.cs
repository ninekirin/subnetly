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
        var adapters = new ComboBox { ItemsSource = networks.Select(n => $"{n.Adapter.Name}   {n.Address}   ·   {n.Net}").ToArray(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var info = Stack();
        var devices = Stack();
        var target = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var routes = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var range = new TextBox { Watermark = T("RouteHint") };
        var panel = Stack(adapters, info, Label(T("Routes")), routes, range, Label(T("Target")), target);
        var destination = networks[0].Net;
        var custom = false;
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
                var subnet = target.SelectedIndex < matches.Count ? matches[target.SelectedIndex] :
                    new Subnet(0, T("Discover"), net.Adapter.Name, destination, custom ? "" : net.Gateway, Notes: custom ? "" : $"{T("Dns")}  {net.DnsServers}");
                vm.Data.Change(() => vm.Select(vm.Data.ApplyDevices(subnet, chosen)));
                filterText = "";
                dialog.Close(); Build();
            }
            catch (Exception ex) { Error(dialog, ex); }
        }, true);
        var browse = Btn("Browse", () => { });
        void SelectInterface()
        {
            selected.Clear(); devices.Children.Clear(); info.Children.Clear(); save.IsEnabled = false;
            var n = networks[adapters.SelectedIndex];
            info.Children.Add(Label($"{T("Mask")}  {Network.Ip(n.Net.Mask)}      {T("Gateway")}  {n.Gateway}"));
            info.Children.Add(new SelectableTextBlock { Text = $"{T("Dns")}  {n.DnsServers}", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            custom = Value(range) != "";
            browse.IsEnabled = false;
            target.ItemsSource = null;
            try { destination = custom ? new Network(Value(range)) : n.Net; }
            catch (FormatException) { return; }
            if (custom && (!RoutedNetworks.IsPrivate(destination) || destination.Prefix < 24)) return;
            browse.IsEnabled = true;
            matches = vm.Data.Subnets().Where(s => s.Net.ToString() == destination.ToString()).ToList();
            var labels = matches.Select(s => $"{s.Folder}  ·  {s.Name}  {s.Net}").ToList();
            if (!matches.Any(s => s.Folder == T("Discover"))) labels.Add(T("Add"));
            target.ItemsSource = labels;
            target.SelectedIndex = Math.Max(0, matches.FindIndex(s => s.Id == vm.Current?.Id));
        }
        void UpdateRoutes()
        {
            var n = networks[adapters.SelectedIndex];
            routes.ItemsSource = RoutedNetworks.Parse(routing, n.Adapter.Name, n.Address.ToString())
                .Distinct().Prepend(T("Local")).ToArray();
            routes.SelectedIndex = 0;
        }
        routes.SelectionChanged += (_, _) =>
        {
            if (routes.SelectedIndex >= 0) range.Text = routes.SelectedIndex == 0 ? "" : routes.SelectedItem?.ToString();
        };
        range.TextChanged += (_, _) => { if (range.IsEnabled) SelectInterface(); };
        dialog.Opened += async (_, _) =>
        {
            var token = stop.Token;
            routing = await RoutedNetworks.Read(token);
            if (!token.IsCancellationRequested && range.IsEnabled && Value(range) == "") UpdateRoutes();
        };
        browse.Click += async (_, _) =>
        {
            SelectInterface();
            if (!browse.IsEnabled) return;
            var token = stop.Token;
            routes.IsEnabled = range.IsEnabled = adapters.IsEnabled = browse.IsEnabled = save.IsEnabled = false;
            devices.Children.Clear(); selected.Clear();
            devices.Children.Add(Label(T("Looking")));
            try
            {
                var result = custom ? (Devices: await RoutedNetworks.Check(destination, token), Bonjour: true)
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
                        Content = Label($"{e.IP}     {e.Mac}     {e.Host}    ·    {router}  {T(device.Source)}"),
                        IsChecked = device.Source is "Active" or "Bonjour" or "Local"
                    };
                    var hint = string.Join("\n", new[] { MacVendor.Lookup(e.Mac), device.Service }.Where(t => t != ""));
                    if (hint.Length > 0) ToolTip.SetTip(check, hint);
                    selected.Add((check, device)); devices.Children.Add(check);
                }
                save.IsEnabled = selected.Count > 0;
            }
            catch (Exception ex) { if (!token.IsCancellationRequested) Error(dialog, ex); }
            finally { routes.IsEnabled = range.IsEnabled = adapters.IsEnabled = browse.IsEnabled = true; }
        };
        adapters.SelectionChanged += (_, _) => { UpdateRoutes(); SelectInterface(); };
        UpdateRoutes();
        panel.Children.Add(Row(browse, save, Btn("Close", dialog.Close)));
        panel.Children.Add(Label(T("NeighborHint")));
        panel.Children.Add(new ScrollViewer { Content = devices, MaxHeight = 320 });
        SelectInterface();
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
