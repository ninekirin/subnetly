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
        try
        {
            if (!vm.Table || vm.Current is not { } subnet || refreshTable == null)
            {
                vm.Data.Step(redo);
                RefreshSelection();
                return;
            }

            var db = vm.Data;
            var subnets = db.Subnets();
            var fields = db.Parameters();
            var prior = inspector.Content == null ? null : db.Entries(subnet, editingAddress, editingAddress).FirstOrDefault();
            db.Step(redo);
            var restored = db.Parameters();
            if (!subnets.SequenceEqual(db.Subnets()) || fields.Count != restored.Count ||
                fields.Zip(restored).Any(pair => pair.First.Name != pair.Second.Name ||
                    !pair.First.Options.SequenceEqual(pair.Second.Options)))
            {
                RefreshSelection();
                return;
            }

            // Address edits leave the table, filters and current cell in place.
            checkingDevices?.Cancel();
            if (inspector.Content != null)
            {
                var entry = db.Entries(subnet, editingAddress, editingAddress).FirstOrDefault();
                if (entry != prior) Inspect(subnet, entry ?? new Entry(editingAddress), false);
            }
            refreshTable();
            UpdateCheckButton();
            UpdateHistory();
        }
        catch (Exception ex) { Error(this, ex); }
    }

    NativeMenu? menuBar;
    string? menuLanguage;
    readonly Dictionary<string, NativeMenuItem> nativeItems = new();
    void RefreshNativeCommands()
    {
        foreach (var pair in nativeItems) pair.Value.IsEnabled = Enabled(pair.Key);
        if (nativeItems.TryGetValue("AutoSave", out var toggle)) toggle.IsChecked = vm.Options.AutoSave;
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
                if (key == "-") { menu.Items.Add(new NativeMenuItemSeparator()); continue; }
                var item = new NativeMenuItem(MenuTitle(key)) { Gesture = Shortcuts.GetValueOrDefault(key) };
                if (key == "AutoSave") item.ToggleType = NativeMenuItemToggleType.CheckBox;
                if (key == "Recent") item.Menu = nativeRecent = new NativeMenu();
                else item.Click += (_, _) => InvokeCommand(key);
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

    void Sidebar(DockPanel side)
    {
        bool sameFile = shownStore == vm.Data;
        var offset = sameFile ? sidebarScroll?.Offset ?? default : default;
        if (!sameFile) filterText = "";
        shownStore = vm.Data;
        var filter = new TextBox { Text = filterText, Watermark = T("Filter") };
        var order = new ComboBox { ItemsSource = new[] { T("Manual"), T("SortName"), T("SortIP") }, SelectedIndex = sort, HorizontalAlignment = HorizontalAlignment.Stretch };
        var list = Stack();
        list.Spacing = 3;
        list.Margin = new(0, 0, 0, 12);
        var all = vm.Data.Subnets();
        var visible = new List<(Subnet Subnet, Button Button)>();
        void Choose(Subnet subnet)
        {
            vm.Select(subnet);
            inspector.Content = null;
            foreach (var (item, button) in visible)
            {
                button.Background = item.Id == subnet.Id ? Selection : Brushes.Transparent;
                if (item.Id != subnet.Id) continue;
                button.Focus();
                button.BringIntoView();
            }
            ShowAddresses();
            RefreshNativeCommands();
        }
        list.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Up or Key.Down)) return;
            var index = visible.FindIndex(pair => pair.Button.IsFocused);
            if (index < 0) return;
            e.Handled = true;
            int next = index + (e.Key == Key.Down ? 1 : -1);
            if (next >= 0 && next < visible.Count) Choose(visible[next].Subnet);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        void Render()
        {
            visible.Clear();
            list.Children.Clear();
            var groups = all.GroupBy(s => s.Folder);
            foreach (var group in sort == 1 ? groups.OrderBy(g => g.Key).AsEnumerable() : groups)
            {
                var matches = group.Where(s => $"{s.Folder} {s.Name} {s.Net} {s.Vlan}".Contains(filterText, StringComparison.OrdinalIgnoreCase));
                if (!matches.Any()) continue;
                var title = Label(group.Key == "" ? T("Ungrouped") : group.Key, 13, true);
                var header = new Border { Child = title, Background = Brushes.Transparent, Padding = new(4), ContextMenu = Actions(group.Key, null) };
                list.Children.Add(header);
                foreach (var s in sort switch { 1 => matches.OrderBy(s => s.Name), 2 => matches.OrderBy(s => s.Net.Start), _ => matches })
                {
                    var b = PlainButton("Edit", () => Choose(s));
                    visible.Add((s, b));
                    b.Content = s.Name == "" ? Label(s.Net.ToString(), 14, true) : Stack(Label(s.Name, 14, true), Label(s.Net.ToString(), 12));
                    if (b.Content is StackPanel lines) lines.Spacing = 2;
                    b.HorizontalAlignment = HorizontalAlignment.Stretch;
                    b.Background = s.Id == vm.Current?.Id ? Selection : Brushes.Transparent;
                    b.ContextMenu = Actions(group.Key, s);
                    list.Children.Add(b);
                }
            }
        }
        filter.TextChanged += (_, _) => { if (filterText != Value(filter)) { filterText = Value(filter); Render(); } };
        order.SelectionChanged += (_, _) => { if (order.SelectedIndex >= 0 && sort != order.SelectedIndex) { sort = order.SelectedIndex; Render(); } };
        var arrange = Btn("Arrange", Arrange);
        arrange.IsEnabled = all.Count > 1;
        var controls = Stack(filter, order, arrange);
        controls.Margin = new(0, 9, 0, 14);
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
        if (subnet == null)
        {
            Add("DeleteGroup", () =>
            {
                var count = vm.Data.Subnets().Count(s => s.Folder == group);
                var title = Label(group == "" ? T("Ungrouped") : group, 16, true);
                var warning = Label(string.Format(T("DeleteGroupAsk"), count));
                warning.TextWrapping = TextWrapping.Wrap;
                Form("DeleteGroup", Stack(title, warning), () =>
                {
                    vm.Data.Change(() => vm.Data.DeleteGroup(group));
                    if (vm.Current?.Folder == group) vm.Select(vm.Data.Subnets().FirstOrDefault());
                }, "Delete");
            });
        }
        return menu;
    }

}
