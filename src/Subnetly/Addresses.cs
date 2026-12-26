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
        var totalPages = Label("");
        var pager = Row(prev, Label(T("Page")), page, totalPages, next);
        var hide = new CheckBox { Content = T("HideAvailable"), IsChecked = vm.HideAvailable };
        var layout = Stack(head, Label(summary), info, toolbar, hide, legend, pager, area);
        if (!string.IsNullOrWhiteSpace(s.Name)) layout.Children.Insert(0, Label(s.Name, 23, true));
        layout.Margin = new(18);
        layout.MinWidth = 570;
        refreshTable = null;
        if (vm.Table)
        {
            layout.Children.Remove(area);
            layout.MinWidth = 0;
            var panel = new DockPanel();
            Attach(panel, layout);
            panel.Children.Add(area);
            center.Content = panel;
        }
        else center.Content = Scroll(layout);

        void Render()
        {
            var pages = vm.Pages;
            vm.Page = Math.Min(vm.Page, pages - 1);
            pager.IsVisible = pages > 1;
            totalPages.Text = $"/ {pages}";
            page.Text = (vm.Page + 1).ToString();
            prev.IsEnabled = vm.Page > 0;
            next.IsEnabled = vm.Page + 1 < pages;
            if (vm.Table)
            {
                area.Content = BuildTable(s);
                return;
            }
            var grid = new Grid { ColumnDefinitions = new(string.Join(',', Enumerable.Repeat("*", 16))) };
            for (int i = 0; i < Math.Min(16, (n.Total + 15) / 16); i++) grid.RowDefinitions.Add(new RowDefinition(32, GridUnitType.Pixel));
            Button? selectedCell = null;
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
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    MinHeight = 0,
                    MinWidth = 0,
                    Content = label,
                    Cursor = new Cursor(StandardCursorType.Hand),
                    BorderThickness = new(1)
                };
                cell.PointerEntered += (_, _) => cell.BorderBrush = Accent;
                cell.PointerExited += (_, _) => cell.BorderBrush = selectedCell == cell ? Accent : null;
                ToolTip.SetTip(cell, string.Join("\n", new[] { entry.IP, T(kind), entry.Host, entry.Mac, entry.Port, entry.Description, string.Join("\n", values.Select(pair => $"{pair.Key}  {pair.Value}")) }.Where(t => t != "")));
                bool editable = n.Contains(entry.Address);
                cell.Click += (_, _) =>
                {
                    if (selectedCell != null) selectedCell.BorderBrush = null;
                    selectedCell = cell;
                    cell.BorderBrush = Accent;
                    if (inspector.Content != null && editingAddress != entry.Address) Inspect(s, entry, false);
                };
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
                {
                    int offset = (int)(entry.Address - vm.Offset);
                    Grid.SetColumn(cell, offset % 16);
                    Grid.SetRow(cell, offset / 16);
                    grid.Children.Add(cell);
                }
            }
            area.Content = count == 0 ? Label(T("None")) : grid;
        }
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter && vm.FindNext()) { inspector.Content = null; Render(); } };
        input.TextChanged += (_, _) =>
        {
            if (input != search || vm.Query == Value(input)) return;
            vm.Query = Value(input);
            if (vm.Compact) { vm.Page = 0; Render(); return; }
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
            if (vm.Compact) vm.Page = 0;
            vm.Filter = filter.SelectedIndex == 0 ? null : (State)(filter.SelectedIndex - 1);
            if (vm.Filter == State.Available && hide.IsChecked == true)
            {
                hide.IsChecked = false;
                return;
            }
            Render();
        };
        hide.IsCheckedChanged += (_, _) =>
        {
            if (vm.Table) vm.Page = 0;
            vm.HideAvailable = hide.IsChecked == true;
            if (vm.HideAvailable && vm.Filter == State.Available)
            {
                filter.SelectedIndex = 0;
                return;
            }
            inspector.Content = null;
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
            var previous = vm.Data.Entries(s, e.Address, e.Address).FirstOrDefault() ?? new Entry(e.Address);
            if (previous != e) vm.Data.Change(() => vm.Data.Save(s, e));
            UpdateHistory();
            bool keepOpen = inspector.Content != null && editingAddress == e.Address;
            var editorOffset = editorScroll?.Offset ?? default;
            if (vm.Table && refreshTable != null)
            {
                if (vm.Compact && !vm.Visible().Any(row => row.Address == e.Address)) ShowAddresses();
                else refreshTable(e.Address);
                var used = vm.Data.Used(s);
                footer.Text = $"{T("Used")}  {used}/{s.Net.Usable}  ·  {(double)used / s.Net.Usable:P1}      {T("Available")}  {s.Net.Usable - used}";
            }
            else
            {
                ShowAddresses();
                UpdateLayout();
                if (center.Content is ScrollViewer scroll) scroll.Offset = offset;
            }
            if (keepOpen)
            {
                Inspect(s, vm.Data.Entries(s, e.Address, e.Address).FirstOrDefault() ?? new Entry(e.Address), false);
                UpdateLayout();
                editorScroll!.Offset = editorOffset;
            }
        }
        catch (Exception ex) { Error(this, ex); }
    }

    readonly List<Control> editorFields = [];
    void FocusField(int index)
    {
        if (index >= editorFields.Count) return;
        var field = editorFields[index];
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (inspector.Content == null || !editorFields.Contains(field)) return;
            field.Focus();
            field.BringIntoView();
        }, Avalonia.Threading.DispatcherPriority.Input);
    }

    long editingAddress;
    ScrollViewer? editorScroll;
    double inspectorWidth = 300;

    void Inspect(Subnet s, Entry e, bool focus)
    {
        editorFields.Clear();
        editingAddress = e.Address;
        saveEditor = null;
        void CloseEditor() => inspector.Content = null;
        var dismiss = Btn("Close", CloseEditor);
        dismiss.Content = new PathIcon
        {
            Width = 12,
            Height = 12,
            Data = Geometry.Parse("M0 1.4 L1.4 0 6 4.6 10.6 0 12 1.4 7.4 6 12 10.6 10.6 12 6 7.4 1.4 12 0 10.6 4.6 6 Z")
        };
        dismiss.Width = 34;
        dismiss.Padding = new(0);
        dismiss.Background = Brushes.Transparent;
        dismiss.HorizontalContentAlignment = HorizontalAlignment.Center;
        ToolTip.SetTip(dismiss, T("Close"));
        Avalonia.Automation.AutomationProperties.SetName(dismiss, T("Close"));
        var title = new DockPanel { Margin = new(0, 0, 0, 10) };
        Attach(title, dismiss, Dock.Right);
        title.Children.Add(Label(e.IP, 19, true));
        var panel = Stack(Row(Btn("Copy", () => Copy(e)), Label(T(Kind(s, e)))));
        var layout = new DockPanel();
        Attach(layout, title);
        var actions = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 6 };
        Attach(layout, actions, Dock.Bottom);
        var frame = new DockPanel { Width = Math.Clamp(inspectorWidth, 255, Math.Max(255, Bounds.Width * .55)) };
        var grip = new Border { Width = 7, Background = Line, Cursor = new Cursor(StandardCursorType.SizeWestEast) };
        ToolTip.SetTip(grip, T("ResizeEditor"));
        double startX = 0, startWidth = 0;
        grip.PointerPressed += (_, args) =>
        {
            if (!args.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
            startX = args.GetPosition(this).X;
            startWidth = frame.Width;
            args.Pointer.Capture(grip);
        };
        grip.PointerMoved += (_, args) =>
        {
            if (args.Pointer.Captured != grip) return;
            frame.Width = inspectorWidth = Math.Clamp(startWidth + startX - args.GetPosition(this).X, 255, Math.Max(255, Bounds.Width * .55));
        };
        grip.PointerReleased += (_, args) => { if (args.Pointer.Captured == grip) args.Pointer.Capture(null); };
        Attach(frame, grip, Dock.Left);
        layout.Children.Add(editorScroll = new ScrollViewer { Content = panel });
        frame.Children.Add(Box(layout));
        inspector.Content = frame;
        if (!s.Net.Contains(e.Address)) return;
        var mac = Field(panel, "Mac", e.Mac);
        var host = Field(panel, "Host", e.Host);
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
                editorFields.Add(box);
                panel.Children.Add(box);
                inputs[field.Name] = () => Value(box);
            }
            else
            {
                var choices = field.Options.Prepend("").Append(previous).Distinct().ToArray();
                var combo = new ComboBox { ItemsSource = choices, SelectedIndex = Array.IndexOf(choices, previous), HorizontalAlignment = HorizontalAlignment.Stretch };
                panel.Children.Add(Label(field.Name));
                editorFields.Add(combo);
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
        notes.VerticalContentAlignment = VerticalAlignment.Top;
        notes.TextWrapping = TextWrapping.Wrap;
        notes.MinHeight = 68;
        saveEditor = () => SaveAddress(s, new(e.Address, (State)state.SelectedIndex, Value(host), Value(mac), Value(notes), Value(port), Extras()));
        var save = Btn("Save", saveEditor, true);
        ToolTip.SetTip(save, Hint("Save"));
        RefreshNativeCommands();
        actions.Margin = new(0, 12, 0, 0);
        foreach (var button in new[] { save, Btn("Release", () => SaveAddress(s, new(e.Address))), Btn("Close", CloseEditor) })
        {
            Grid.SetColumn(button, actions.Children.Count);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Padding = new(2, 4);
            actions.Children.Add(button);
        }
        // The IP is read-only, so its column focuses the first editable field.
        editorFields.InsertRange(0, [mac, mac, host, state, port, notes]);
        if (focus) FocusField(1);
    }
}

internal static class DisplayExtensions
{
    public static string DefaultIfBlank(this string value) => value == "" ? "—" : value;
}
