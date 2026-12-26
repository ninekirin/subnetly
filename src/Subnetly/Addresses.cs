using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

using static Subnetly.Network;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    static readonly string[] States = Enum.GetNames<State>();
    static readonly string[] Colors = ["#25828DAA", "#6136B68D", "#69EFAD37", "#635883EF", "#828B91A3", "#87916BCB", "#8881C9DB"];
    static string Kind(Subnet s, Entry e)
    {
        if (e.Address == s.Router) return "Gateway";
        if (!s.Net.Contains(e.Address)) return e.Address == s.Net.Start ? "Network" : "Broadcast";
        return e.Status.ToString();
    }

    static Control TableRow(params string[] values)
    {
        var row = new Grid { ColumnDefinitions = new("150,135,160,115,135,200" + string.Concat(Enumerable.Repeat(",160", values.Length - 6))), Margin = new(10, 6) };
        for (int i = 0; i < values.Length; i++)
        {
            var label = Label(values[i], 13, i == 0);
            Grid.SetColumn(label, i);
            row.Children.Add(label);
        }
        return row;
    }

    void ShowAddresses()
    {
        var s = vm.Current!;
        var n = s.Net;
        var used = vm.Data.Used(s);
        footer.Text = $"{T("Used")}  {used}/{n.Usable}  ·  {(double)used / n.Usable:P1}      {T("Available")}  {n.Usable - used}";
        var head = Row(Label(n.ToString(), 21, true), Btn("Edit", () => SubnetForm(s)), Btn("Delete", () => DeleteSubnet(s)));
        string summary = $"{T("Network")}  {Ip(n.Start)}     {T("Broadcast")}  {Ip(n.End)}     {T("Gateway")}  {s.Gateway.DefaultIfBlank()}";
        var info = Label($"{Ip(n.First)} — {Ip(n.Last)}     {T("Vlan")}  {s.Vlan.DefaultIfBlank()}     {s.Notes}");
        var input = search = new TextBox { Width = 190, Watermark = T("Search"), Text = vm.Query };
        var filter = new ComboBox { ItemsSource = States.Prepend("All").Select(T).ToArray(), SelectedIndex = vm.Filter is State f ? (int)f + 1 : 0, Width = 125 };
        var toolbar = Row(input, filter, Btn("Find", () => { if (vm.FindNext()) Go(vm.Page); }), Btn("Grid", () => { vm.Table = false; ShowAddresses(); }, !vm.Table),
            Btn("Table", () => { vm.Table = true; ShowAddresses(); }, vm.Table));
        var legend = new WrapPanel();
        string[] names = [.. States, "Network", "Broadcast", "Gateway"];
        for (int i = 0; i < names.Length; i++)
        {
            var chip = Row(new Border { Background = Brush.Parse(Colors[i]), Width = 12, Height = 12, CornerRadius = new(3) }, Label(T(names[i]), 12));
            chip.Margin = new(0, 2, 13, 2);
            legend.Children.Add(chip);
        }

        var area = new ContentControl();
        var page = new TextBox { Width = 95, Text = (vm.Page + 1).ToString() };
        void Go(long target)
        {
            vm.Page = Math.Clamp(target, 0, vm.Pages - 1);
            inspector.Content = null;
            ShowAddresses();
        }
        page.KeyDown += (_, e) => { if (e.Key == Key.Enter && long.TryParse(Value(page), out long p) && p > 0) Go(p - 1); };
        var prev = Btn("Prev", () => Go(vm.Page - 1));
        var next = Btn("Next", () => Go(vm.Page + 1));
        var pager = Row(prev, Label(T("Page")), page, Label($"/ {vm.Pages}"), next);
        pager.IsVisible = vm.Pages > 1;
        var layout = Stack(head, Label(summary), info, toolbar, legend, pager, area);
        layout.Margin = new(18);
        layout.MinWidth = 570;
        center.Content = Scroll(layout);

        void Render()
        {
            page.Text = (vm.Page + 1).ToString();
            prev.IsEnabled = vm.Page > 0;
            next.IsEnabled = vm.Page + 1 < vm.Pages;
            var grid = new Grid { ColumnDefinitions = new(string.Join(',', Enumerable.Repeat("*", 16))) };
            for (int i = 0; i < Math.Min(16, (n.Total + 15) / 16); i++) grid.RowDefinitions.Add(new RowDefinition(32, GridUnitType.Pixel));
            var fields = vm.Data.Parameters();
            var table = Stack(TableRow([T("IP"), T("Host"), T("Mac"), T("Status"), T("Port"), T("Description"), .. fields.Select(f => f.Name)]));
            table.Spacing = 2; table.MinWidth = 900 + 160 * fields.Count;
            int count = 0;
            foreach (var entry in vm.Visible())
            {
                count++;
                var kind = Kind(s, entry);
                var values = entry.Values();
                int index = Array.IndexOf(names, kind);
                var label = Label((entry.Address & 255).ToString(), 12, index >= 4);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                var cell = new Button
                {
                    Background = Brush.Parse(Colors[index]),
                    CornerRadius = new(5),
                    Margin = new(1.5),
                    Padding = new(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    HorizontalContentAlignment = vm.Table ? HorizontalAlignment.Stretch : HorizontalAlignment.Center,
                    MinHeight = 0,
                    MinWidth = 0,
                    Content = vm.Table ? TableRow([entry.IP, entry.Host, entry.Mac, T(kind), entry.Port, entry.Description, .. fields.Select(f => values.GetValueOrDefault(f.Name, ""))]) : label,
                    Cursor = new Cursor(StandardCursorType.Hand),
                    BorderThickness = new(1)
                };
                cell.PointerEntered += (_, _) => cell.BorderBrush = Accent;
                cell.PointerExited += (_, _) => cell.BorderBrush = null;
                ToolTip.SetTip(cell, string.Join("\n", new[] { entry.IP, T(kind), entry.Host, entry.Mac, entry.Port, entry.Description, string.Join("\n", values.Select(pair => $"{pair.Key}  {pair.Value}")) }.Where(t => t != "")));
                bool editable = n.Contains(entry.Address);
                cell.Click += (_, _) => Inspect(s, entry, false);
                cell.DoubleTapped += (_, _) => Inspect(s, entry, true);
                var menu = new ContextMenu();
                foreach (string key in new[] { "Copy", "Edit", "Release" })
                {
                    var item = new MenuItem { Header = T(key), IsEnabled = editable || key == "Copy" };
                    item.Click += (_, _) =>
                    {
                        if (key == "Edit") Inspect(s, entry, true);
                        else if (key == "Copy") Copy(entry);
                        else SaveAddress(s, new(entry.Address));
                    };
                    menu.Items.Add(item);
                }
                cell.ContextMenu = menu;
                if (vm.Table) table.Children.Add(cell);
                else
                {
                    int offset = (int)(entry.Address - vm.Offset);
                    Grid.SetColumn(cell, offset % 16);
                    Grid.SetRow(cell, offset / 16);
                    grid.Children.Add(cell);
                }
            }
            area.Content = count == 0 ? Label(T("None")) : vm.Table ? table : grid;
        }
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter && vm.FindNext()) { inspector.Content = null; Render(); } };
        input.TextChanged += (_, _) =>
        {
            if (input != search || vm.Query == Value(input)) return;
            vm.Query = Value(input);
            try
            {
                long target = Parse(vm.Query);
                if (target >= n.Start && target <= n.End) vm.Page = (target - n.Start) / 256;
            }
            catch (FormatException) { }
            Render();
        };
        filter.SelectionChanged += (_, _) =>
        {
            if (filter.SelectedIndex < 0) return;
            vm.Filter = filter.SelectedIndex == 0 ? null : (State)(filter.SelectedIndex - 1);
            Render();
        };
        Render();
    }

    async void Copy(Entry e)
    {
        try { if (Clipboard != null) await Clipboard.SetTextAsync(e.IP); }
        catch (Exception ex) { Error(this, ex); }
    }

    void SaveAddress(Subnet s, Entry e)
    {
        try
        {
            var offset = (center.Content as ScrollViewer)?.Offset ?? default;
            vm.Data.Change(() => vm.Data.Save(s, e));
            UpdateHistory();
            inspector.Content = null;
            ShowAddresses();
            UpdateLayout();
            if (center.Content is ScrollViewer scroll) scroll.Offset = offset;
        }
        catch (Exception ex) { Error(this, ex); }
    }

    void Inspect(Subnet s, Entry e, bool focus)
    {
        saveEditor = null;
        var panel = Stack(Label(e.IP, 19, true), Row(Btn("Copy", () => Copy(e)), Btn("Close", () => inspector.Content = null)), Label(T(Kind(s, e))));
        panel.Width = 220;
        inspector.Content = Box(new ScrollViewer { Content = panel });
        if (!s.Net.Contains(e.Address)) return;
        var host = Field(panel, "Host", e.Host);
        var mac = Field(panel, "Mac", e.Mac);
        mac.LostFocus += (_, _) => mac.Text = MacAddress.Normalize(Value(mac));
        var port = Field(panel, "Port", e.Port);
        var values = e.Values();
        var inputs = new Dictionary<string, Func<string>>();
        foreach (var field in vm.Data.Parameters())
        {
            var previous = values.GetValueOrDefault(field.Name, "");
            if (field.Options.Length == 0)
            {
                var box = new TextBox { Text = previous };
                panel.Children.Add(Label(field.Name));
                panel.Children.Add(box);
                inputs[field.Name] = () => Value(box);
            }
            else
            {
                var choices = field.Options.Prepend("").Append(previous).Distinct().ToArray();
                var combo = new ComboBox { ItemsSource = choices, SelectedIndex = Array.IndexOf(choices, previous), HorizontalAlignment = HorizontalAlignment.Stretch };
                panel.Children.Add(Label(field.Name));
                panel.Children.Add(combo);
                inputs[field.Name] = () => combo.SelectedItem?.ToString() ?? "";
            }
        }
        string Extras()
        {
            foreach (var (key, get) in inputs)
            {
                if (get() == "") values.Remove(key); else values[key] = get();
            }
            return Entry.Pack(values);
        }
        panel.Children.Add(Label(T("Status")));
        var state = new ComboBox { ItemsSource = States.Select(T).ToArray(), SelectedIndex = (int)Workspace.Effective(s, e), HorizontalAlignment = HorizontalAlignment.Stretch };
        panel.Children.Add(state);
        var notes = Field(panel, "Description", e.Description);
        notes.AcceptsReturn = true;
        notes.TextWrapping = TextWrapping.Wrap;
        notes.Height = 96;
        saveEditor = () => SaveAddress(s, new(e.Address, (State)state.SelectedIndex, Value(host), Value(mac), Value(notes), Value(port), Extras()));
        var save = Btn("Save", saveEditor, true);
        ToolTip.SetTip(save, Hint("Save"));
        RefreshNativeCommands();
        panel.Children.Add(Row(save,
            Btn("Release", () => SaveAddress(s, new(e.Address)))));
        if (focus) host.Focus();
    }
}

internal static class DisplayExtensions
{
    public static string DefaultIfBlank(this string value) => value == "" ? "—" : value;
}
