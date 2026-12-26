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
        undoButton.IsEnabled = vm.Data.CanUndo;
        redoButton.IsEnabled = vm.Data.CanRedo;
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
    readonly Dictionary<string,NativeMenuItem> nativeItems=new();
    void SetMenus()
    {
        if (!OperatingSystem.IsMacOS()) return;
        if(menuBar!=null && menuLanguage==Language)
        {
            foreach(var key in FileKeys) nativeItems[key].IsEnabled=FileEnabled(key);
            return;
        }
        menuLanguage=Language;
        var bar=menuBar??new NativeMenu();
        bar.Items.Clear();
        nativeItems.Clear();
        NativeMenu Section(string title)
        {
            var menu = new NativeMenu();
            bar.Items.Add(new NativeMenuItem(T(title)) { Menu = menu });
            return menu;
        }
        void Item(NativeMenu menu, string key, Action action, bool enabled = true)
        {
            var item = new NativeMenuItem(T(key)) { IsEnabled = enabled };
            item.Click += (_, _) => { if (IsEnabled) action(); };
            menu.Items.Add(item);
            nativeItems[key]=item;
        }
        var file = Section("Data");
        foreach (var key in FileKeys) Item(file, key, () => FileAction(key), FileEnabled(key));
        var edit = Section("Edit");
        Item(edit, "Undo", () => Step(false));
        Item(edit, "Redo", () => Step(true));
        Item(edit, "Add", () => SubnetForm(null));
        var tools = Section("Tools");
        Item(tools, "Calc", Calculator);
        Item(tools, "Discover", Discover);
        Item(tools, "Fields", Fields);
        Item(tools, "Settings", Settings);
        Item(tools, "About", About);
        if(menuBar==null) NativeMenu.SetMenu(this, bar);
        menuBar=bar;
    }

    static readonly string[] FileKeys = ["New", "Open", "Backup", "Restore", "ReadExcel", "Import", "Excel", "Export"];
    bool FileEnabled(string key) => vm.Current != null || key is not ("Import" or "Export" or "Excel");

    void Sidebar(DockPanel side)
    {
        bool sameFile = shownStore == vm.Data;
        var offset = sameFile ? sidebarScroll?.Offset ?? default : default;
        if (!sameFile) filterText = "";
        shownStore = vm.Data;
        undoButton = Btn("Undo", () => Step(false));
        redoButton = Btn("Redo", () => Step(true));
        undoButton.Content = "←";
        redoButton.Content = "→";
        ToolTip.SetTip(undoButton, T("Undo"));
        ToolTip.SetTip(redoButton, T("Redo"));
        UpdateHistory();
        var filter = new TextBox { Text = filterText, Watermark = T("Filter") };
        var order = new ComboBox { ItemsSource = new[] { T("Manual"), T("SortName"), T("SortIP") }, SelectedIndex = sort, HorizontalAlignment = HorizontalAlignment.Stretch };
        var list = Stack();
        list.Margin = new(0, 12);
        var all = vm.Data.Subnets();
        void Render()
        {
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
                    var b = Btn("Edit", () => { vm.Select(s); Build(); });
                    b.Content = s.Name == "" ? Label(s.Net.ToString(), 14, true) : Stack(Label(s.Name, 14, true), Label(s.Net.ToString(), 12));
                    b.HorizontalAlignment = HorizontalAlignment.Stretch;
                    b.Background = s.Id == vm.Current?.Id ? Brush.Parse("#304165DC") : Brushes.Transparent;
                    b.ContextMenu = Actions(group.Key, s);
                    list.Children.Add(b);
                }
            }
        }
        filter.TextChanged += (_, _) => { filterText = Value(filter); Render(); };
        order.SelectionChanged += (_, _) => { if (order.SelectedIndex >= 0) { sort = order.SelectedIndex; Render(); } };
        Attach(side, Stack(Btn("Discover", Discover), Row(undoButton, redoButton, Btn("Fields", Fields)), filter, order));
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
