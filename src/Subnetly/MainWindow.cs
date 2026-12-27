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
    TextBlock autoSaveStatus = Label("");
    ContentControl statusBar = new();
    TextBox? search;
    static readonly IBrush BrandBlue = Brush.Parse("#4165DC");
    static readonly IBrush Line = Brush.Parse("#38939597");
    static readonly IBrush[] StateBrushes =
    [
        Brush.Parse("#13939597"), // available
        Brush.Parse("#395794D5"), // assigned
        Brush.Parse("#55F5DF4D"), // reserved
        Brush.Parse("#40987AC4"), // DHCP
        Brush.Parse("#6887898C"), // network
        Brush.Parse("#59E67B65"), // broadcast
        Brush.Parse("#5636A9A0")  // gateway
    ];

    static void StyleSelection(DataGrid grid, bool cellsOnly = false)
    {
        foreach (var state in new[] { "Selected", "SelectedHovered", "SelectedUnfocused", "SelectedHoveredUnfocused" })
        {
            grid.Resources[$"DataGridRow{state}BackgroundBrush"] = cellsOnly ? Brushes.Transparent : Selection;
            grid.Resources[$"DataGridRow{state}BackgroundOpacity"] = 1d;
        }
        grid.Resources["DataGridCellFocusVisualPrimaryBrush"] = Outline;
        grid.Resources["DataGridCellFocusVisualSecondaryBrush"] = Brushes.Transparent;
    }

    static readonly KeyModifiers Mod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    internal async Task StartAsync(string? document)
    {
        try
        {
            var path = document ?? vm.StartupFile();
            if (path != null && document == null) await OpenRecent(path);
            else if (path != null) await OpenDatabase(path);
            else if (vm.IsOpen) Build();
        }
        catch (Exception ex) { Error(this, ex); }
    }

    public MainWindow(Workspace workspace)
    {
        vm = workspace;
        ChooseDocumentPath = PickDocumentPath;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Workspace.IsDirty)) UpdateTitle();
        };
        Closing += (_, e) => { if (DeferExit(Close)) e.Cancel = true; };
        if (OperatingSystem.IsWindows())
        {
            using var icon = typeof(MainWindow).Assembly.GetManifestResourceStream("Subnetly.Assets.Window.png")!;
            Icon = new WindowIcon(icon);
        }
        DataContext = vm;
        Width = 1220; Height = 870; MinWidth = 860; MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        pulse.Tick += (_, _) => online.Opacity = .80 + .20 * Math.Cos(Environment.TickCount64 * Math.Tau / 2400);
        Closed += (_, _) => { ResetSignals(); vm.Dispose(); };
        SizeChanged += (_, _) =>
        {
            if (inspector.Content is DockPanel frame) frame.MaxWidth = EditorLimit();
        };
        ActualThemeVariantChanged += (_, _) => RefreshHighlights();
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
        foreach (var child in children) child.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    static Button PlainButton(string key, Action action)
    {
        var b = new Button { Content = T(key), CornerRadius = new(6), MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center, Padding = new(12, 4) };
        b.Click += (_, _) => action();
        return b;
    }

    static Button Btn(string key, Action action, bool primary = false)
    {
        var button = PlainButton(key, action);
        if (primary) palette.StylePrimary(button);
        else ThemePalette.StyleNeutral(button);
        return button;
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
        ResetSignals();
        Application.Current!.RequestedThemeVariant = vm.Options.Theme switch
        {
            1 => ThemeVariant.Light,
            2 => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
        ApplyPalette();
        SetMenus();
        Content = null;
        matrixScroll = null;
        activeSelection = null;
        fitCurrentColumns = null;
        inspector = new(); center = new(); footer = Label("");
        search = null;
        saveEditor = null;
        editorChanged = null;
        editorSave = null;
        inspector.PropertyChanged += (_, e) => { if (e.Property == ContentControl.ContentProperty) UpdateTitle(); };
        UpdateTitle();
        var root = new DockPanel();
        statusBar = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new(18, 7) };

        var side = new DockPanel { Width = 236, Margin = new(14) };
        var logo = new PathIcon { Data = Geometry.Parse("M0,0 H9 V9 H0 Z M12,0 H21 V9 H12 Z M0,12 H9 V21 H0 Z M12,12 H18 V18 H12 Z"), Foreground = BrandBlue, Width = 23, Height = 23 };
        var files = fileMenu = MenuButton("Data", FileKeys);
        RefreshRecentMenus();
        var edit = MenuButton("Edit", EditKeys);
        var tools = MenuButton("Tools", ToolKeys);
        if (vm.IsOpen && !vm.IsUntitled) ToolTip.SetTip(files, vm.Data.Path);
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
        var bottom = Row(Btn("Settings", Settings), Btn("About", About));
        bottom.Margin = new(0, 14, 0, 0);
        Attach(side, bottom, Dock.Bottom);
        add.IsVisible = vm.IsOpen;
        if (vm.IsOpen) Sidebar(side);
        else
        {
            shownStore = null;
            side.Children.Add(new Border());
        }
        Attach(root, Box(side, 0), Avalonia.Controls.Dock.Left);
        Attach(root, inspector, Avalonia.Controls.Dock.Right);
        Attach(root, statusBar, Dock.Bottom);
        root.Children.Add(center);
        Content = root;
        if (!vm.IsOpen || vm.Current == null)
        {
            statusBar.Content = CreateAutoSaveStatus();
            var message = Label(T(vm.IsOpen ? "Empty" : "NoFile"), vm.IsOpen ? 20 : 18, true);
            message.TextAlignment = TextAlignment.Center;
            var actions = vm.IsOpen ? Row(Btn("Add", () => SubnetForm(null), true)) :
                Row(Btn("Open", () => FileAction("Open"), true), Btn("New", () => FileAction("New")));
            actions.HorizontalAlignment = HorizontalAlignment.Center;
            var empty = Stack(message, actions);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.Spacing = 16;
            center.Content = empty;
        }
        else ShowAddresses();
    }

}
