using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow : Window
{
    readonly Workspace vm;
    ContentControl center = new();
    ContentControl inspector = new();
    TextBlock footer = Label("");
    TextBox? search;
    static readonly IBrush Accent = Brush.Parse("#4165DC");
    static readonly IBrush Tint = Brush.Parse("#10828DAA");
    static readonly IBrush Line = Brush.Parse("#31828DAA");
    static readonly KeyModifiers Mod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    public MainWindow() : this(new Workspace()) { }

    public MainWindow(Workspace workspace)
    {
        vm = workspace;
        DataContext = vm;
        Width = 1220; Height = 870; MinWidth = 860; MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Closed += (_, _) => vm.Dispose();
        Opened += (_, _) => { if (vm.OpenFailed) Error(this, new IOException()); };
        KeyDown += (_, e) =>
        {
            if (e.KeyModifiers != Mod) return;
            switch (e.Key)
            {
                case Key.F: search?.Focus(); search?.SelectAll(); break;
                case Key.N: SubnetForm(null); break;
                case Key.O: FileAction("Open"); break;
                default: return;
            }
            e.Handled = true;
        };
        Build();
    }

    static TextBlock Label(string text, double size = 13, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };

    static StackPanel Stack(params Control[] children)
    {
        var panel = new StackPanel { Spacing = 9 };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    static StackPanel Row(params Control[] children)
    {
        var row = Stack(children);
        row.Orientation = Orientation.Horizontal;
        return row;
    }

    static Button Btn(string key, Action action, bool primary = false)
    {
        var b = new Button { Content = T(key), CornerRadius = new(6), Padding = new(12, 6) };
        if (primary) { b.Background = Accent; b.Foreground = Brushes.White; }
        b.Click += (_, _) => action();
        return b;
    }

    static Border Box(Control child, int padding = 14) => new()
    {
        Child = child,
        Padding = new(padding),
        Background = Tint,
        BorderBrush = Line,
        BorderThickness = new(1),
        CornerRadius = new(8)
    };

    static ScrollViewer Scroll(Control c) => new()
    {
        Content = c,
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
    };

    static void Attach(DockPanel panel, Control c, Dock side = Dock.Top)
    {
        DockPanel.SetDock(c, side);
        panel.Children.Add(c);
    }

    void Build()
    {
        Application.Current!.RequestedThemeVariant = vm.Options.Theme switch
        {
            1 => ThemeVariant.Light,
            2 => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
        Title = $"Subnetly   ·   {Path.GetFileName(vm.Data.Path)}";
        Content = null;
        inspector = new(); center = new(); footer = Label("");
        search = null;
        var root = new DockPanel();
        var status = new DockPanel { Margin = new(18, 9) };
        Attach(status, Label(T("Brand"), 12), Avalonia.Controls.Dock.Right);
        status.Children.Add(footer);
        Attach(root, status, Avalonia.Controls.Dock.Bottom);
        var side = new DockPanel { Width = 222, Margin = new(14) };
        var logo = new PathIcon { Data = Geometry.Parse("M0,0 H9 V9 H0 Z M12,0 H21 V9 H12 Z M0,12 H9 V21 H0 Z M12,12 H18 V18 H12 Z"), Foreground = Accent, Width = 23, Height = 23 };
        var files = Btn("Data", () => { });
        files.Flyout = new MenuFlyout();
        foreach (var key in new[] { "New", "Open", "Backup", "Restore", "Import", "Export" })
        {
            var item = new MenuItem { Header = T(key), IsEnabled = vm.Current != null || key is not ("Import" or "Export") };
            item.Click += (_, _) => FileAction(key);
            ((MenuFlyout)files.Flyout).Items.Add(item);
        }
        ToolTip.SetTip(files, vm.Data.Path);
        var add = Btn("Add", () => SubnetForm(null), true);
        add.HorizontalAlignment = HorizontalAlignment.Stretch;
        add.HorizontalContentAlignment = HorizontalAlignment.Center;
        Attach(side, Stack(Row(logo, Label("Subnetly", 22, true)), Row(files, Btn("Calc", Calculator)), add));
        Attach(side, Row(Btn("Settings", Settings), Btn("About", About)), Avalonia.Controls.Dock.Bottom);
        var list = Stack();
        list.Margin = new(0, 16);
        foreach (var group in vm.Data.Subnets().GroupBy(s => s.Folder))
        {
            list.Children.Add(Label(group.Key == "" ? T("Group") : group.Key, 12, true));
            foreach (var s in group)
            {
                var b = Btn("Edit", () => { vm.Select(s); Build(); });
                b.Content = Stack(Label(s.Name == "" ? s.Net.ToString() : s.Name, 14, true), Label(s.Net.ToString(), 12));
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.Background = s.Id == vm.Current?.Id ? Brush.Parse("#304165DC") : Brushes.Transparent;
                list.Children.Add(b);
            }
        }
        side.Children.Add(new ScrollViewer { Content = list });
        Attach(root, Box(side, 0), Avalonia.Controls.Dock.Left);
        Attach(root, inspector, Avalonia.Controls.Dock.Right);
        root.Children.Add(center);
        Content = root;
        footer.Text = "";
        if (vm.Current == null)
            center.Content = new Border { Child = Stack(Label(T("Empty"), 20, true), Btn("Add", () => SubnetForm(null), true)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        else ShowAddresses();
    }

}
