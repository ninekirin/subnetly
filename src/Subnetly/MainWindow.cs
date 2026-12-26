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
        KeyDown += HandleKey;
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

    static void PressFeedback(Button button)
    {
        button.Transitions = new Avalonia.Animation.Transitions
        {
            new Avalonia.Animation.TransformOperationsTransition
            {
                Property=RenderTransformProperty,
                Duration=TimeSpan.FromMilliseconds(135),
                Easing=new Avalonia.Animation.Easings.BackEaseOut()
            }
        };
        button.PropertyChanged += (_, e) =>
        {
            if (e.Property == Button.IsPressedProperty)
                button.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(button.IsPressed ? "scale(0.93)" : "scale(1)");
        };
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
        Title = vm.IsOpen ? Path.GetFileName(vm.Data.Path) : "Subnetly";
        SetMenus();
        Content = null;
        inspector = new(); center = new(); footer = Label("");
        search = null;
        saveEditor = null;
        var root = new DockPanel();
        footer.Margin = new(18, 9);
        footer.IsVisible = vm.Current != null;
        Attach(root, footer, Avalonia.Controls.Dock.Bottom);
        var side = new DockPanel { Width = 236, Margin = new(14) };
        var logo = new PathIcon { Data = Geometry.Parse("M0,0 H9 V9 H0 Z M12,0 H21 V9 H12 Z M0,12 H9 V21 H0 Z M12,12 H18 V18 H12 Z"), Foreground = Accent, Width = 23, Height = 23 };
        var files = MenuButton("Data", FileKeys);
        var edit = MenuButton("Edit", EditKeys);
        var tools = MenuButton("Tools", ToolKeys);
        if (vm.IsOpen) ToolTip.SetTip(files, vm.Data.Path);
        var add = Btn("Add", () => SubnetForm(null), true);
        add.HorizontalAlignment = HorizontalAlignment.Stretch;
        add.HorizontalContentAlignment = HorizontalAlignment.Center;
        undoButton = HistoryButton(false);
        redoButton = HistoryButton(true);
        UpdateHistory();
        var brand = new DockPanel();
        var arrows = Row(undoButton, redoButton);
        arrows.Spacing = 3;
        Attach(brand, arrows, Dock.Right);
        brand.Children.Add(Row(logo, Label("Subnetly", 21, true)));
        Attach(side, Stack(brand, Row(files, edit, tools), add));
        Attach(side, Row(Btn("Settings", Settings), Btn("About", About)), Avalonia.Controls.Dock.Bottom);
        add.IsVisible = vm.IsOpen;
        if (vm.IsOpen) Sidebar(side); else shownStore = null;
        Attach(root, Box(side, 0), Avalonia.Controls.Dock.Left);
        Attach(root, inspector, Avalonia.Controls.Dock.Right);
        root.Children.Add(center);
        Content = root;
        footer.Text = "";
        if (!vm.IsOpen)
            center.Content = new Border { Child = Stack(Label(T("NoFile"), 18, true), Row(Btn("Open", () => FileAction("Open"), true), Btn("New", () => FileAction("New")))), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        else if (vm.Current == null)
            center.Content = new Border { Child = Stack(Label(T("Empty"), 20, true), Btn("Add", () => SubnetForm(null), true)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        else ShowAddresses();
    }

}
