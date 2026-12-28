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
    static string Kind(Subnet s, Entry e)
    {
        if (e.Address == s.Router) return "Gateway";
        if (!s.Net.Contains(e.Address)) return e.Address == s.Net.Start ? "Network" : "Broadcast";
        return e.Status.ToString();
    }

    ScrollViewer? matrixScroll;

    void UpdateUsage(Subnet s)
    {
        var used = vm.Data.Used(s);
        footer.Text = $"{T("Used")}  {used}/{s.Net.Usable}    {(double)used / s.Net.Usable:P1}      {T("Available")}  {s.Net.Usable - used}";
    }

    void ShowAddresses()
    {
        var s = vm.Current!;
        var n = s.Net;
        footer = Label("");
        UpdateUsage(s);
        var input = search = new TextBox { Width = 190, Watermark = T("Search"), Text = vm.Query };
        var filter = new ComboBox { ItemsSource = States.Prepend("All").Select(T).ToArray(), SelectedIndex = vm.Filter is State f ? (int)f + 1 : 0, Width = 125 };
        var legend = new WrapPanel();
        string[] names = [.. States, "Network", "Broadcast", "Gateway"];
        for (int i = 0; i < names.Length; i++)
        {
            var chip = Row(new Border { Background = StateBrushes[i], Width = 12, Height = 12, CornerRadius = new(3) }, Label(T(names[i]), 12));
            chip.Margin = new(0, 2, 13, 2);
            legend.Children.Add(chip);
        }

        var area = new ContentControl();
        var page = new TextBox { Width = 64, Height = 34, TextWrapping = TextWrapping.NoWrap, Text = (vm.Page + 1).ToString() };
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

        var find = Btn("Find", () => { if (vm.FindNext()) Go(vm.Page); });
        var toolbar = Flow(input, filter, hide, find);
        var columnFilters = new ContentControl { IsVisible = showColumnFilter };
        toolbar.SizeChanged += (_, _) =>
        {
            var width = toolbar.Bounds.Width;
            filter.Width = width < 320 ? 108 : 125;
            input.Width = Math.Clamp(width - filter.Width - 22, 120, 190);
        };
        var bar = new AddressStatusBar(footer, pager);
        statusBar.Content = bar;
        bar.SizeChanged += (_, _) =>
        {
            var compact = bar.Bounds.Width < 340;
            page.Width = compact ? 46 : 64;
            pager.Spacing = compact ? 4 : 9;
            prev.Padding = next.Padding = new Thickness(compact ? 5 : 12, 4);
        };
        var layout = Stack(AddressHeader(s), toolbar);
        if (vm.Table)
        {
            var toggle = Btn("Column", () =>
            {
                showColumnFilter = !showColumnFilter;
                columnFilters.IsVisible = showColumnFilter;
                if (columnFilters.Content is WrapPanel fields && fields.Children.Last() is TextBox query)
                {
                    if (showColumnFilter) query.Focus();
                    else query.Text = "";
                }
            });
            toggle.Margin = new(0, 0, 0, 6);
            toolbar.Children.Add(toggle);
            layout.Children.Add(columnFilters);
            columnFilters.Margin = new(0, -6, 0, 10);
        }
        layout.Margin = new(18, 14, 18, 0);
        layout.Spacing = 10;
        refreshTable = null;
        activeSelection = null;
        fitCurrentColumns = null;
        matrixScroll = null;
        var panel = new DockPanel();
        var header = new ScrollViewer { Content = layout };
        panel.SizeChanged += (_, _) => header.MaxHeight = Math.Max(110, panel.Bounds.Height * .48);
        Attach(panel, header);
        if (vm.Table)
            panel.Children.Add(area);
        else
        {
            layout.Children.Add(legend);
            // Only the grid needs a minimum width and horizontal scrolling.
            var scroll = matrixScroll = Scroll(area);
            scroll.Margin = new(18, 10, 18, 0);
            scroll.SizeChanged += (_, _) => area.Width = Math.Max(520, scroll.Bounds.Width);
            panel.Children.Add(scroll);
        }
        center.Content = panel;

        void UpdatePager()
        {
            var pages = vm.Pages;
            vm.Page = Math.Min(vm.Page, pages - 1);
            pager.IsVisible = pages > 1;
            find.IsVisible = pages > 1 && (vm.Query.Length > 0 || vm.Filter != null || vm.HideAvailable);
            totalPages.Text = $"/ {pages}";
            page.Text = (vm.Page + 1).ToString();
            prev.IsEnabled = vm.Page > 0;
            next.IsEnabled = vm.Page + 1 < pages;
        }

        void Render()
        {
            UpdatePager();
            if (vm.Table)
            {
                area.Content = BuildTable(s, columnFilters, UpdatePager);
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
                    Background = StateBrushes[index],
                    CornerRadius = new(5),
                    Margin = new(1.5),
                    Padding = new(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    MinHeight = 0,
                    MinWidth = 0,
                    Content = Indicator(s, entry) is { } signal ? WithIndicator(label, signal) : label,
                    Cursor = new Cursor(StandardCursorType.Hand),
                    BorderThickness = new(1)
                };
                cell.PointerEntered += (_, _) => cell.BorderBrush = Outline;
                cell.PointerExited += (_, _) => cell.BorderBrush = selectedCell == cell ? Outline : null;
                ToolTip.SetTip(cell, string.Join("\n", new[] { entry.IP, T(kind), entry.Host, entry.Mac, MacVendor.Lookup(entry.Mac), entry.Port, entry.Description, string.Join("\n", values.Select(pair => $"{pair.Key}  {pair.Value}")) }.Where(t => t != "")));
                bool editable = n.Contains(entry.Address);
                cell.Click += (_, _) =>
                {
                    if (selectedCell != null) selectedCell.BorderBrush = null;
                    selectedCell = cell;
                    cell.BorderBrush = Outline;
                    if (inspector.Content == null || editingAddress != entry.Address) Inspect(s, entry, true);
                };
                var menu = new ContextMenu();
                foreach (string key in new[] { "Copy", "CopyProperties", "Edit", "Release" })
                {
                    var item = new MenuItem { Header = T(key), IsEnabled = editable || key is "Copy" or "CopyProperties" };
                    item.Click += (_, _) =>
                    {
                        if (key == "Edit") Inspect(s, entry, true);
                        else if (key == "Copy") Copy(entry.IP);
                        else if (key == "CopyProperties") CopyProperties(s, entry);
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
            vm.Data.View.HideAvailable = vm.HideAvailable;
            SaveViewPreferences();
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

    void CopyProperties(Subnet subnet, Entry entry)
    {
        var status = T(Kind(subnet, entry));
        if (entry.Address == subnet.Router) status += $" ({T(Workspace.Effective(subnet, entry).ToString())})";
        Copy(AddressProperties.ClipboardText(entry, status, vm.Data.Parameters()));
    }

    async void Copy(string text)
    {
        try { if (Clipboard != null) await Clipboard.SetTextAsync(text); }
        catch (Exception ex) { Error(this, ex); }
    }

    bool SaveAddress(Subnet s, Entry e)
    {
        try
        {
            var offset = matrixScroll?.Offset ?? default;
            var previous = vm.Data.Entries(s, e.Address, e.Address).FirstOrDefault() ?? new Entry(e.Address);
            if (previous != e)
            {
                vm.Data.Change(() => vm.Data.Save(s, e));
                checkingDevices?.Cancel();
                if (Workspace.Effective(s, e) == State.Available) signals.Remove(e.Address);
                UpdateCheckButton();
            }
            UpdateHistory();
            bool keepOpen = inspector.Content != null && editingAddress == e.Address;
            var editorOffset = editorScroll?.Offset ?? default;
            if (vm.Table && refreshTable != null)
            {
                refreshTable();
            }
            else
            {
                ShowAddresses();
                UpdateLayout();
                if (matrixScroll != null) matrixScroll.Offset = offset;
            }
            if (keepOpen)
            {
                Inspect(s, vm.Data.Entries(s, e.Address, e.Address).FirstOrDefault() ?? new Entry(e.Address), false);
                UpdateLayout();
                editorScroll!.Offset = editorOffset;
            }
            return true;
        }
        catch (Exception ex) { Error(this, ex); return false; }
    }

    readonly List<Control> editorFields = [];
    void FocusField(int index, TableSelection? source = null)
    {
        if (index >= editorFields.Count) return;
        var field = editorFields[index];
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (source?.HasRange == true || inspector.Content == null || !editorFields.Contains(field)) return;
            field.Focus();
            field.BringIntoView();
        }, Avalonia.Threading.DispatcherPriority.Input);
    }

    long editingAddress;
    ScrollViewer? editorScroll;
    double inspectorWidth = 300;
    double EditorLimit() => Math.Max(255, Math.Min(Bounds.Width * .55, Bounds.Width - 560));

    void RefreshInspector(Subnet subnet, Entry updated, int[]? clearedColumns)
    {
        // A cell clear must not discard drafts in other fields or commit them to disk.
        var draft = clearedColumns != null && DraftChanged ? editorFields.ToArray() : [];
        Inspect(subnet, updated, false);
        for (int i = 1; i < draft.Length; i++)
        {
            if (clearedColumns!.Contains(i)) continue;
            if (draft[i] is TextBox text && editorFields[i] is TextBox input) input.Text = text.Text;
            if (draft[i] is ComboBox choice && editorFields[i] is ComboBox target) target.SelectedItem = choice.SelectedItem;
        }
    }

    void Inspect(Subnet s, Entry e, bool focus)
    {
        editorFields.Clear();
        editingAddress = e.Address;
        saveEditor = null;
        editorSave = null;
        editorChanged = null;
        void CloseEditor() => inspector.Content = null;
        var dismiss = PlainButton("Close", CloseEditor);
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
        Func<Entry> current = () => e;
        var panel = Stack(Flow(Btn("Copy", () => Copy(e.IP)), Btn("CopyProperties", () => CopyProperties(s, current())),
            Label(T(Kind(s, e)))));
        var layout = new DockPanel();
        Attach(layout, title);
        var actions = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 6 };
        Attach(layout, actions, Dock.Bottom);
        var frame = new DockPanel { Width = inspectorWidth, MaxWidth = EditorLimit() };
        var grip = new Border { Width = 7, Background = Line, Cursor = new Cursor(StandardCursorType.SizeWestEast) };
        ToolTip.SetTip(grip, T("ResizeEditor"));
        double startX = 0, startWidth = 0;
        grip.PointerPressed += (_, args) =>
        {
            if (!args.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
            startX = args.GetPosition(this).X;
            startWidth = frame.Bounds.Width;
            args.Pointer.Capture(grip);
        };
        grip.PointerMoved += (_, args) =>
        {
            if (args.Pointer.Captured != grip) return;
            frame.Width = inspectorWidth = Math.Clamp(startWidth + startX - args.GetPosition(this).X, 255, EditorLimit());
        };
        grip.PointerReleased += (_, args) => { if (args.Pointer.Captured == grip) args.Pointer.Capture(null); };
        Attach(frame, grip, Dock.Left);
        layout.Children.Add(editorScroll = new ScrollViewer { Content = panel });
        frame.Children.Add(Box(layout));
        inspector.Content = frame;
        if (!s.Net.Contains(e.Address)) return;
        var mac = Field(panel, "Mac", e.Mac);
        ShowVendor(panel, mac);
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
        current = () => new(e.Address, (State)state.SelectedIndex, Value(host), MacAddress.Normalize(Value(mac)),
            Value(notes), Value(port), Extras());
        saveEditor = () => SaveAddress(s, current());
        var initial = current();
        editorChanged = () => current() != initial;
        var save = editorSave = Btn(vm.Options.AutoSave ? "Save" : "Apply", () => saveEditor(), true);
        UpdateTitle();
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
        foreach (var field in editorFields.Distinct())
        {
            if (field is TextBox text) text.TextChanging += (_, _) => UpdateTitle();
            if (field is ComboBox choice) choice.SelectionChanged += (_, _) => UpdateTitle();
        }
        if (focus) FocusField(1);
    }
}

internal static class DisplayExtensions
{
    public static string DefaultIfBlank(this string value) => value == "" ? "—" : value;
}

// Measure translated labels and actual page counts before deciding whether to wrap.
internal sealed class AddressStatusBar : Panel
{
    readonly Control stats;
    readonly Control pager;

    internal AddressStatusBar(Control stats, Control pager)
    {
        MinHeight = 34;
        Children.Add(this.stats = stats);
        Children.Add(this.pager = pager);
    }

    bool Wrap(double width) => pager.IsVisible && stats.DesiredSize.Width + 16 + pager.DesiredSize.Width > width;

    protected override Size MeasureOverride(Size available)
    {
        stats.Measure(available);
        pager.Measure(Size.Infinity);
        var left = stats.DesiredSize;
        var right = pager.DesiredSize;
        return Wrap(available.Width)
            ? new Size(Math.Max(left.Width, right.Width), left.Height + 6 + right.Height)
            : new Size(left.Width + right.Width, Math.Max(left.Height, right.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        var left = stats.DesiredSize;
        var right = pager.DesiredSize;
        var wrap = Wrap(size.Width);
        stats.Arrange(new Rect(0, wrap ? 0 : (size.Height - left.Height) / 2, left.Width, left.Height));
        pager.Arrange(new Rect(size.Width - right.Width, wrap ? size.Height - right.Height : (size.Height - right.Height) / 2,
            right.Width, right.Height));
        return size;
    }
}
