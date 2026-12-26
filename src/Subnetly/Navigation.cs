using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    ScrollViewer? sidebarScroll;
    Store? shownStore;
    int sort;
    string filterText = "";
    Button undoButton = null!, redoButton = null!;

    void UpdateHistory()
    {
        undoButton.IsEnabled = vm.IsOpen && vm.Data.CanUndo;
        redoButton.IsEnabled = vm.IsOpen && vm.Data.CanRedo;
        undoButton.Opacity = undoButton.IsEnabled ? 1 : 0.26;
        redoButton.Opacity = redoButton.IsEnabled ? 1 : 0.26;
        RefreshNativeCommands();
    }

    void RefreshSelection()
    {
        var list = vm.Data.Subnets();
        var selected = list.FirstOrDefault(s => s.Id == vm.Current?.Id);
        if (selected == null) vm.Select(list.FirstOrDefault());
        else
        {
            vm.Current = selected;
            vm.Page = Math.Min(vm.Page, vm.Pages - 1);
        }
        Build();
    }

    void Step(bool redo)
    {
        try { vm.Data.Step(redo); RefreshSelection(); }
        catch (Exception ex) { Error(this, ex); }
    }

    NativeMenu? menuBar;
    string? menuLanguage;
    readonly Dictionary<string, NativeMenuItem> nativeItems = new();
    void RefreshNativeCommands()
    {
        foreach (var pair in nativeItems) pair.Value.IsEnabled = Enabled(pair.Key);
    }
    void SetMenus()
    {
        if (!OperatingSystem.IsMacOS()) return;
        if (menuBar != null && menuLanguage == Language) return;
        menuLanguage = Language;
        var bar = menuBar ?? new NativeMenu();
        bar.Items.Clear();
        nativeItems.Clear();
        void Section(string title, string[] keys)
        {
            var menu = new NativeMenu();
            bar.Items.Add(new NativeMenuItem(T(title)) { Menu = menu });
            menu.Opening += (_, _) => RefreshNativeCommands();
            foreach (var key in keys)
            {
                var item = new NativeMenuItem(MenuTitle(key)) { Gesture = Shortcuts.GetValueOrDefault(key) };
                item.Click += (_, _) => InvokeCommand(key);
                menu.Items.Add(item);
                nativeItems[key] = item;
            }
        }
        Section("Data", FileKeys);
        Section("Edit", EditKeys);
        Section("Tools", ToolKeys);
        if (menuBar == null) NativeMenu.SetMenu(this, bar);
        menuBar = bar;
    }

    static readonly string[] FileKeys = ["New", "Open", "CloseFile", "Backup", "Restore", "ReadExcel", "Import", "Excel", "Export"];
    void Sidebar(DockPanel side)
    {
        bool sameFile = shownStore == vm.Data;
        var offset = sameFile ? sidebarScroll?.Offset ?? default : default;
        if (!sameFile) filterText = "";
        shownStore = vm.Data;
        var filter = new TextBox { Text = filterText, Watermark = T("Filter") };
        var order = new ComboBox { ItemsSource = new[] { T("Manual"), T("SortName"), T("SortIP") }, SelectedIndex = sort, HorizontalAlignment = HorizontalAlignment.Stretch };
        var list = Stack();
        list.Margin = new(0, 12);
        var all = vm.Data.Subnets();
        void Render()
        {
            list.Children.Clear();
            var targets = new List<(Control Row, string Group, long? Id)>();
            void AddRow(Control content, string folder, long? id)
            {
                var row = new DockPanel();
                var grip = new Border
                {
                    Width = 21,
                    Background = Brushes.Transparent,
                    Cursor = new Cursor(StandardCursorType.SizeNorthSouth),
                    Child = new PathIcon { Width = 9, Height = 15, Opacity = .55, Data = Geometry.Parse("M0 0h3v3h-3z M6 0h3v3h-3z M0 6h3v3h-3z M6 6h3v3h-3z M0 12h3v3h-3z M6 12h3v3h-3z") }
                };
                ToolTip.SetTip(grip, T("Drag"));
                Attach(row, grip, Dock.Left);
                row.Children.Add(content);
                targets.Add((row, folder, id));
                list.Children.Add(row);
                Control? highlighted = null;
                void Reset() { if (highlighted != null) highlighted.Opacity = 1; highlighted = null; row.Opacity = 1; }
                grip.PointerPressed += (_, e) => { if (e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) { e.Pointer.Capture(grip); row.Opacity = .45; } };
                grip.PointerCaptureLost += (_, _) => Reset();
                grip.PointerMoved += (_, e) =>
                {
                    if (e.Pointer.Captured != grip) return;
                    var y = e.GetPosition(list).Y;
                    var dest = targets.Where(t => id == null ? t.Id == null : t.Id != null && t.Group == folder).LastOrDefault(t => t.Row.Bounds.Top <= y);
                    if (highlighted != null) highlighted.Opacity = 1;
                    highlighted = dest.Row;
                    if (highlighted != null) highlighted.Opacity = .6;
                    if (sidebarScroll != null)
                    {
                        var pos = e.GetPosition(sidebarScroll).Y;
                        sidebarScroll.Offset += new Vector(0, pos < 24 ? -18 : pos > sidebarScroll.Bounds.Height - 24 ? 18 : 0);
                    }
                };
                grip.PointerReleased += (_, e) =>
                {
                    if (e.Pointer.Captured != grip) return;
                    var target = targets.FirstOrDefault(t => t.Row == highlighted);
                    e.Pointer.Capture(null);
                    if (target.Row == null || target.Row == row) return;
                    var groups = all.GroupBy(s => s.Folder).Select(g => g.ToList()).ToList();
                    static void Move<T>(List<T> rows, int from, int to) { var item = rows[from]; rows.RemoveAt(from); rows.Insert(to, item); }
                    int index = groups.FindIndex(g => g[0].Folder == folder);
                    if (id == null) Move(groups, index, groups.FindIndex(g => g[0].Folder == target.Group));
                    else { var items = groups[index]; Move(items, items.FindIndex(s => s.Id == id), items.FindIndex(s => s.Id == target.Id)); }
                    try { vm.Data.Change(() => vm.Data.Reorder(groups.SelectMany(g => g))); sort = 0; RefreshSelection(); }
                    catch (Exception ex) { Error(this, ex); }
                };
            }
            var groups = all.GroupBy(s => s.Folder);
            foreach (var group in sort == 1 ? groups.OrderBy(g => g.Key).AsEnumerable() : groups)
            {
                var matches = group.Where(s => $"{s.Folder} {s.Name} {s.Net} {s.Vlan}".Contains(filterText, StringComparison.OrdinalIgnoreCase));
                if (!matches.Any()) continue;
                var title = Label(group.Key == "" ? T("Ungrouped") : group.Key, 13, true);
                var header = new Border { Child = title, Background = Brushes.Transparent, Padding = new(4), ContextMenu = Actions(group.Key, null) };
                AddRow(header, group.Key, null);
                foreach (var s in sort switch { 1 => matches.OrderBy(s => s.Name), 2 => matches.OrderBy(s => s.Net.Start), _ => matches })
                {
                    var b = Btn("Edit", () => { vm.Select(s); Build(); });
                    b.Content = s.Name == "" ? Label(s.Net.ToString(), 14, true) : Stack(Label(s.Name, 14, true), Label(s.Net.ToString(), 12));
                    b.HorizontalAlignment = HorizontalAlignment.Stretch;
                    PressFeedback(b);
                    b.Background = s.Id == vm.Current?.Id ? Brush.Parse("#304165DC") : Brushes.Transparent;
                    b.ContextMenu = Actions(group.Key, s);
                    AddRow(b, group.Key, s.Id);
                }
            }
        }
        filter.TextChanged += (_, _) => { filterText = Value(filter); Render(); };
        order.SelectionChanged += (_, _) => { if (order.SelectedIndex >= 0) { sort = order.SelectedIndex; Render(); } };
        var controls = Stack(filter, order);
        controls.Margin = new(0, 9, 0, 0);
        Attach(side, controls);
        sidebarScroll = new ScrollViewer { Content = list };
        var scroll = sidebarScroll;
        scroll.Loaded += (_, _) => scroll.Offset = offset;
        side.Children.Add(scroll);
        Render();
    }

    ContextMenu Actions(string group, Subnet? subnet)
    {
        var menu = new ContextMenu();
        void Add(string key, Action action)
        {
            var item = new MenuItem { Header = T(key) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("Rename", () =>
        {
            var body = Stack();
            var name = Field(body, subnet == null ? "Group" : "Name", subnet?.Name ?? group);
            Form("Rename", body, () =>
            {
                vm.Data.Change(() =>
                {
                    if (subnet == null) vm.Data.RenameGroup(group, Value(name));
                    else vm.Data.Save(subnet with { Name = Value(name) });
                });
                vm.Current = vm.Data.Subnets().FirstOrDefault(s => s.Id == vm.Current?.Id);
            });
        });
        if (subnet != null) { Add("Edit", () => SubnetForm(subnet)); Add("Delete", () => DeleteSubnet(subnet)); }
        else Add("Add", () => SubnetForm(null, group));
        void Move(int delta)
        {
            try
            {
                var groups = vm.Data.Subnets().GroupBy(s => s.Folder).Select(g => g.ToList()).ToList();
                var gi = groups.FindIndex(g => g[0].Folder == group);
                static void Swap<TItem>(List<TItem> items, int i, int j)
                {
                    if (i >= 0 && j >= 0 && j < items.Count) (items[i], items[j]) = (items[j], items[i]);
                }
                if (subnet == null) Swap(groups, gi, gi + delta);
                else
                {
                    int index = groups[gi].FindIndex(s => s.Id == subnet.Id);
                    Swap(groups[gi], index, index + delta);
                }
                sort = 0;
                vm.Data.Change(() => vm.Data.Reorder(groups.SelectMany(g => g)));
                RefreshSelection();
            }
            catch (Exception ex) { Error(this, ex); }
        }
        Add("Up", () => Move(-1));
        Add("Down", () => Move(1));
        return menu;
    }

    void Fields()
    {
        var fields = vm.Data.Parameters();
        var select = new ComboBox { ItemsSource = fields.Select(p => p.Name).Prepend(T("NewField")).ToArray(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var panel = Stack(select);
        var name = Field(panel, "Name");
        name.Watermark = T("Device");
        var options = Field(panel, "Options");
        options.AcceptsReturn = true;
        options.Height = 200;
        select.SelectionChanged += (_, _) =>
        {
            var p = select.SelectedIndex > 0 ? fields[select.SelectedIndex - 1] : null;
            name.Text = p?.Name ?? "";
            name.IsReadOnly = p != null;
            options.Text = string.Join(Environment.NewLine, p?.Options ?? []);
        };
        Form("Fields", panel, () =>
        {
            if (select.SelectedIndex == 0 && fields.Any(p => p.Name.Equals(Value(name), StringComparison.OrdinalIgnoreCase))) throw new FormatException();
            vm.Data.Change(() => vm.Data.Define(new(Value(name), Value(options).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))));
        });
    }
}
