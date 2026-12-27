using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

[assembly: AvaloniaTestApplication(typeof(Subnetly.Tests.DesktopTests))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]
namespace Subnetly.Tests;

public class DesktopTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [AvaloniaFact]
    public void TextSelectionStaysVisibleAcrossThemeChanges()
    {
        var input = new TextBox { Text = "device-01" };
        var label = new SelectableTextBlock { Text = "192.0.2.1" };
        var window = new Window { Content = new StackPanel { Children = { input, label } } };
        window.Show();
        try
        {
            input.Focus();
            input.SelectAll();
            static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark, ThemeVariant.Light })
            {
                window.RequestedThemeVariant = theme;
                window.UpdateLayout();
                var presenter = Assert.Single(input.GetVisualDescendants().OfType<TextPresenter>());
                var dark = theme == ThemeVariant.Dark;
                var text = Color.Parse(dark ? "#DEDEDE" : "#383838");
                Assert.Equal(input.Text, input.SelectedText);
                Assert.Equal(text, ColorOf(presenter.SelectionForegroundBrush));
                Assert.Equal(text, ColorOf(label.SelectionForegroundBrush));
                Assert.Equal(Color.Parse(dark ? "#000000" : "#C8C8C8"), ColorOf(presenter.SelectionBrush));
                Assert.Equal(Color.Parse(dark ? "#505050" : "#C8C8C8"), ColorOf(label.SelectionBrush));
                if (dark)
                    Assert.Contains(input.GetVisualDescendants().OfType<Border>(),
                        b => b.Background is ISolidColorBrush brush && brush.Color == Color.Parse("#383838"));
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PrimaryButtonsDarkenOnHoverAndAgainOnPress()
    {
        foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            foreach (var palette in ThemePalette.All)
            {
                var button = new Button { Content = Texts.T("Save") };
                palette.StylePrimary(button);
                var window = new Window { Content = button, RequestedThemeVariant = theme };
                window.Show();
                try
                {
                    window.UpdateLayout();
                    var presenter = button.GetVisualDescendants().OfType<ContentPresenter>().First();
                    Color Background() => Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color;
                    int Brightness() => Background().R + Background().G + Background().B;
                    Assert.Equal(palette.Primary.Color, Background());
                    var normal = Brightness();
                    var point = button.TranslatePoint(new Point(8, 8), window)!.Value;
                    window.MouseMove(point);
                    var hover = Brightness();
                    Assert.True(hover < normal);
                    window.MouseDown(point, MouseButton.Left);
                    Assert.True(Brightness() < hover);
                    Assert.Equal(Colors.White, Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Foreground).Color);
                    window.MouseUp(point, MouseButton.Left);
                    Assert.Equal(hover, Brightness());
                    button.IsEnabled = false;
                    Assert.NotEqual(palette.Primary.Color, Background());
                    Assert.NotEqual(hover, Brightness());
                }
                finally { window.Close(); }
            }
    }

    [AvaloniaFact]
    public void NeutralButtonsDarkenAcrossThemeChangesAndStayStillWhenDisabled()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var vm = new Workspace(new Store(Path.Combine(dir.FullName, "buttons.subnetly"), true));
            vm.Data.Save(new(0, "", "", new("10.0.0.0/29")));
            vm.Select(vm.Data.Subnets().Single());
            var window = new MainWindow(vm);
            window.Show();
            try
            {
                var buttons = window.GetLogicalDescendants().OfType<Button>().ToList();
                Button Find(string key) => buttons.Single(b => Equals(b.Content, Texts.T(key)));
                var more = buttons.Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == Texts.T("SubnetActions"));
                foreach (var button in new[] { Find("Settings"), Find("Grid"), more })
                    foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark, ThemeVariant.Light })
                    {
                        window.RequestedThemeVariant = theme;
                        window.UpdateLayout();
                        var presenter = button.GetVisualDescendants().OfType<ContentPresenter>().First();
                        double Brightness()
                        {
                            var brush = Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background);
                            double alpha = brush.Color.A / 255d * brush.Opacity;
                            double surface = theme == ThemeVariant.Light ? 255 : 32;
                            return brush.Color.R * alpha + surface * (1 - alpha);
                        }
                        var point = button.TranslatePoint(new Point(8, 8), window)!.Value;
                        var normal = Brightness();
                        window.MouseMove(point);
                        var hover = Brightness();
                        window.MouseDown(point, MouseButton.Left);
                        var pressed = Brightness();
                        Assert.True(normal > hover && hover > pressed, $"{theme}: {normal} → {hover} → {pressed}");
                        var outside = new Point(1, 1);
                        window.MouseMove(outside, RawInputModifiers.LeftMouseButton);
                        window.MouseUp(outside, MouseButton.Left);
                        Assert.Equal(normal, Brightness());
                        button.IsEnabled = false;
                        var disabled = Brightness();
                        window.MouseMove(point);
                        window.MouseDown(point, MouseButton.Left);
                        Assert.Equal(disabled, Brightness());
                        window.MouseUp(point, MouseButton.Left);
                        window.MouseMove(outside);
                        button.IsEnabled = true;
                    }
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public void ClosedWorkspaceIsCenteredAndPaletteIsIndependentOfAppearance()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var vm = new Workspace(new Store(Path.Combine(dir.FullName, "theme.subnetly"), true));
            vm.CloseFile();
            var window = new MainWindow(vm);
            window.Show();
            try
            {
                Button Find(Window owner, string key) => owner.GetLogicalDescendants().OfType<Button>()
                    .Single(b => Equals(b.Content, Texts.T(key)));
                void Click(Window owner, string key) => Find(owner, key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var message = window.GetLogicalDescendants().OfType<TextBlock>().Single(b => b.Text == Texts.T("NoFile"));
                var actions = Assert.IsType<StackPanel>(Find(window, "Open").Parent);
                var pane = Assert.IsType<ContentControl>(message.Parent!.Parent);
                Assert.Equal(Avalonia.Media.TextAlignment.Center, message.TextAlignment);
                foreach (var item in new Control[] { message, actions })
                    Assert.Equal(pane.Bounds.Width / 2, item.TranslatePoint(new Point(item.Bounds.Width / 2, 0), pane)!.Value.X, 1.0);
                Assert.Equal("#ff4165dc", Find(window, "Open").Background!.ToString()!.ToLowerInvariant());
                Click(window, "Settings");
                var dialog = window.OwnedWindows.Single();
                var choices = dialog.GetLogicalDescendants().OfType<RadioButton>().ToArray();
                Assert.Equal(ThemePalette.All.Length, choices.Length);
                Assert.True(choices[0].IsChecked);
                choices[1].IsChecked = true;
                dialog.GetLogicalDescendants().OfType<ComboBox>().Last().SelectedIndex = 2;
                Click(dialog, "Save");
                Assert.Equal(2, vm.Options.Theme);
                Assert.Equal("Lagoon", vm.Options.Palette);
                Assert.Equal(ThemePalette.All[1].Primary, Find(window, "Open").Background);
                var json = System.Text.Json.JsonSerializer.Serialize(vm.Options);
                Assert.Equal(json, System.Text.Json.JsonSerializer.Serialize(System.Text.Json.JsonSerializer.Deserialize<Preferences>(json)));
                Assert.Equal("ClassicBlue", System.Text.Json.JsonSerializer.Deserialize<Preferences>("{}")!.Palette);
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public void BrandIconStaysBlueAcrossThemeChanges()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "icon.subnetly"), true);
            var window = new MainWindow(new Workspace(db));
            window.Show();
            try
            {
                var logo = window.GetLogicalDescendants().OfType<PathIcon>().Single(i => i.Width == 23);
                foreach (var theme in new[] { Avalonia.Styling.ThemeVariant.Dark, Avalonia.Styling.ThemeVariant.Light })
                {
                    window.RequestedThemeVariant = theme;
                    window.UpdateLayout();
                    Assert.Equal(Avalonia.Media.Color.Parse("#4165DC"), Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(logo.Foreground).Color);
                }
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public void PingStatusFollowsManagedAddressesAcrossViewsWithoutWriting()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "signal.subnetly"), true);
            db.Save(new(0, "A", "Office", new("10.0.0.0/16"), "10.0.0.1"));
            var subnet = db.Subnets().Single();
            db.Save(subnet, new(Network.Parse("10.0.0.2"), State.Assigned));
            db.Save(subnet, new(Network.Parse("10.0.1.4"), State.DHCP));
            db.Save(subnet, new(Network.Parse("10.0.0.5"), State.Available, Description: "empty"));
            var addresses = new List<string>();
            var window = new MainWindow(new Workspace(db))
            {
                Echo = (ip, _) => { addresses.Add(ip.ToString()); return Task.FromResult(ip.ToString() != "10.0.0.2"); }
            };
            window.Show();
            try
            {
                void Click(string key) => window.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, Texts.T(key)))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Click("CheckDevices");
                window.UpdateLayout();
                Assert.Equal(["10.0.0.1", "10.0.0.2", "10.0.1.4"], addresses);
                var table = window.GetLogicalDescendants().OfType<DataGrid>().Single();
                var rows = table.ItemsSource.Cast<MainWindow.AddressRow>().ToArray();
                Assert.Equal(Texts.T("Online"), rows[1].Indicator!.Hint);
                Assert.Equal(Texts.T("NoReply"), rows[2].Indicator!.Hint);
                Assert.Null(rows[5].Indicator);
                Assert.Contains(table.GetVisualDescendants().OfType<Border>(), b => b.IsEffectivelyVisible && Equals(ToolTip.GetTip(b), Texts.T("Online")));
                Click("Grid");
                window.UpdateLayout();
                Assert.Contains(window.GetVisualDescendants().OfType<Border>(), b => b.IsEffectivelyVisible && Equals(ToolTip.GetTip(b), Texts.T("Online")));
                Assert.False(db.CanUndo);
                Assert.Equal(3, db.Entries(subnet).Count());
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public void NarrowTableFitsHeadersAndOffscreenValuesAndScrolls()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "width.subnetly"), true);
            db.Save(new(0, "A", "Lab", new("10.100.200.0/24")));
            const string field = "Parking Lot / 充电设备车位编号";
            const string description = "Long description beyond the first visible rows — 车位 200";
            db.Define(new(field, []));
            db.Save(db.Subnets().Single(), new Entry(Network.Parse("10.100.200.200"), State.Assigned,
                Port: "TenGigabitEthernet1/0/48", Description: description));
            var window = new MainWindow(new Workspace(db)) { Width = 860 };
            window.Show();
            try
            {
                window.UpdateLayout();
                var table = window.GetLogicalDescendants().OfType<DataGrid>().Single();
                var rows = table.ItemsSource.Cast<MainWindow.AddressRow>().ToArray();
                Assert.Equal(7, table.Columns.Count);
                Assert.True(table.Columns.Sum(c => c.ActualWidth) > table.Bounds.Width);
                Assert.Contains(table.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>(),
                    bar => bar.Orientation == Avalonia.Layout.Orientation.Horizontal && bar.IsVisible && bar.Maximum > 0);
                for (int i = 0; i < table.Columns.Count; i++)
                {
                    var col = table.Columns[i];
                    var header = Assert.IsType<TextBlock>(col.Header);
                    foreach (var value in rows.Select(r => r.Cells[i]).Append(header.Text!).Distinct())
                    {
                        var probe = new TextBlock { Text = value, FontSize = table.FontSize, FontFamily = table.FontFamily };
                        probe.Measure(Size.Infinity);
                        Assert.True(col.ActualWidth >= probe.DesiredSize.Width + 24, value);
                    }
                }
                Assert.Empty(db.View.Widths);
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task UpdateDialogOpensBeforeResponseAndCancelsSlowProxyRequest()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "updates.subnetly"), true);
            var vm = new Workspace(db);
            var window = new MainWindow(vm);
            window.Show();
            var slow = new TaskCompletionSource<ReleaseUpdate?>();
            CancellationToken first = default;
            var result = window.ShowUpdate(null, (proxy, token) =>
            {
                if (!proxy) return Task.FromResult<ReleaseUpdate?>(null);
                first = token;
                return slow.Task;
            });
            var dialog = window.OwnedWindows.Single();
            var controls = dialog.GetLogicalDescendants();
            Assert.Contains(controls.OfType<TextBlock>(), t => t.Text == Texts.T("Checking"));
            controls.OfType<ComboBox>().Single().SelectedIndex = 1;
            Assert.True(first.IsCancellationRequested);
            Assert.False(vm.Options.UseSystemProxy);
            slow.SetResult(null);
            Assert.Contains(controls.OfType<TextBlock>(), t => t.Text == Texts.T("LatestInstalled"));
            dialog.Close();
            await result;
            window.Close();
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public async Task SelectExcelReportColumnsAndGroupByCustomField()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "report.subnetly"), true);
            db.Save(new(0, "A", "Test", new("10.0.0.0/24")));
            db.Define(new("Branch", []));
            var window = new MainWindow(new Workspace(db));
            window.Show();
            try
            {
                var result = window.ChooseExcelLayout();
                var dialog = window.OwnedWindows.Single();
                dialog.UpdateLayout();
                IEnumerable<T> Find<T>() => dialog.GetLogicalDescendants().OfType<T>();
                var lists = Find<ComboBox>().ToArray();
                Assert.Equal(0, lists[0].SelectedIndex);
                lists[0].SelectedIndex = 2;
                Assert.True(lists[2].IsEffectivelyVisible);
                lists[0].SelectedIndex = 1;
                Assert.True(lists[1].IsEffectivelyVisible);
                lists[1].SelectedItem = "Branch";
                Find<CheckBox>().Single(b => Equals(b.Content, Texts.T("IgnoreSuffix"))).IsChecked = true;
                void Click(string key) => Find<Button>().Single(b => Equals(b.Content, Texts.T(key))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Click("OnlyIp");
                Click("Save");
                var selection = (await result)!.Value;
                Assert.Equal("@Branch", selection.Key);
                Assert.Equal(ExcelLayout.ByValue, selection.Options.Layout);
                Assert.True(selection.Options.IgnoreSuffix);
                Assert.Equal(["IP"], selection.Options.Columns);
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void AutomaticColumnsKeepContentWidthWhenViewportShrinks()
    {
        string[] keys = ["ip", "mac", "host", "status", "port", "description"];
        var widths = new Dictionary<string, double> { ["host"] = 228 };
        foreach (var viewport in new[] { 918, 618, 558, 1100 })
        {
            var sizes = MainWindow.FitWidths(keys, widths, viewport, [136, 168, 104, 90, 104, 130]);
            Assert.Equal(Math.Max(viewport, 856), sizes.Sum());
            Assert.All(sizes, width => Assert.True(width >= 65));
            Assert.Equal(228, sizes[2]);
        }
    }

    [Fact]
    public void ManualWidthsSurviveWhenScrollingIsNecessary()
    {
        var sizes = MainWindow.FitWidths(["ip", "host", "description"],
            new() { ["ip"] = 160, ["description"] = 300 }, 400, [136, 104, 130]);
        Assert.Equal(new double[] { 160, 104, 300 }, sizes);
    }

    [AvaloniaFact]
    public async Task CancellingUpgradeKeepsTheCurrentWorkspaceAndOriginalBytes()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var legacy = Path.Combine(dir.FullName, "legacy.subnetly");
            using (var initial = new Store(legacy, true)) initial.Save(new(0, "A", "Test", new("10.0.0.0/24")));
            using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={legacy};Pooling=False"))
            {
                connection.Open();
                using var sql = connection.CreateCommand();
                sql.CommandText = "DROP TABLE view_settings; PRAGMA user_version=1";
                sql.ExecuteNonQuery();
            }
            var original = File.ReadAllBytes(legacy);
            using var active = new Store(Path.Combine(dir.FullName, "current.subnetly"), true);
            var workspace = new Workspace(active);
            var window = new MainWindow(workspace);
            window.Show();
            try
            {
                var pending = window.OpenDatabase(legacy);
                var dialog = window.OwnedWindows.Single();
                Assert.Equal(Texts.T("Upgrade"), dialog.Title);
                dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, Texts.T("Cancel")))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await pending;
                Assert.Same(active, workspace.Data);
                Assert.Equal(original, File.ReadAllBytes(legacy));
                Assert.Empty(dir.GetFiles("*.v1.*.subnetly"));
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public void DragPinAndHidePersistWhenReopening()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "view.subnetly");
            using var db = new Store(path, true);
            db.Save(new(0, "A", "Test", new("10.0.0.0/24")));
            var window = new MainWindow(new Workspace(db));
            window.Show();
            try
            {
                window.UpdateLayout();
                var table = window.GetLogicalDescendants().OfType<DataGrid>().Single();
                var col = table.Columns[2];
                var header = table.GetVisualDescendants().OfType<DataGridColumnHeader>().Single(h => ReferenceEquals(h.Content, col.Header));
                var edge = header.TranslatePoint(new Point(header.Bounds.Width - 6, 10), window)!.Value;
                var end = new Point(edge.X + 250, edge.Y);
                var width = col.ActualWidth;
                window.MouseDown(edge, MouseButton.Left);
                window.MouseMove(end, RawInputModifiers.LeftMouseButton);
                window.MouseUp(end, MouseButton.Left);
                window.UpdateLayout();
                Assert.Equal(width + 250, col.ActualWidth, 1);
                Assert.Equal(width + 250, db.View.Widths["standard:Host"], 1);
                ((MenuItem)header.ContextMenu!.Items[0]!).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                window.GetLogicalDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, Texts.T("HideAvailable"))).IsChecked = true;
            }
            finally { window.Close(); }
            var workspace = new Workspace(new Store(path));
            var reopened = new MainWindow(workspace);
            reopened.Show();
            try
            {
                reopened.UpdateLayout();
                var table = reopened.GetLogicalDescendants().OfType<DataGrid>().Single();
                Assert.Equal(2, table.FrozenColumnCount);
                Assert.Equal(db.View.Widths["standard:Host"], table.Columns.Single(c => ((TextBlock)c.Header).Text == Texts.T("Host")).ActualWidth, 1);
                var edit = reopened.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, Texts.T("Edit")));
                var reset = Assert.IsType<MenuFlyout>(edit.Flyout).Items.OfType<MenuItem>().Single(m => Equals(m.Header, Texts.T("ResetWidths")));
                reset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Empty(workspace.Data.View.Widths);
                Assert.Equal(2, table.FrozenColumnCount);
                Assert.True(reopened.GetLogicalDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, Texts.T("HideAvailable"))).IsChecked);
            }
            finally { reopened.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public void StatusBarWrapsOnlyWhenBothSidesCannotFit()
    {
        var stats = new Border { Width = 230, Height = 20 };
        var pager = new Border { Width = 270, Height = 34 };
        var bar = new AddressStatusBar(stats, pager);
        void Layout(double width)
        {
            bar.Measure(new Size(width, 100));
            bar.Arrange(new Rect(0, 0, width, bar.DesiredSize.Height));
        }
        Layout(660);
        Assert.Equal(stats.Bounds.Center.Y, pager.Bounds.Center.Y);
        Assert.Equal(660, pager.Bounds.Right);
        var original = stats.Bounds;
        pager.IsVisible = false;
        Layout(660);
        Assert.Equal(34, bar.Bounds.Height);
        Assert.Equal(original, stats.Bounds);
        pager.IsVisible = true;
        Layout(660);
        Assert.Equal(original, stats.Bounds);
        Layout(350);
        Assert.True(stats.Bounds.Bottom < pager.Bounds.Top);
        Assert.Equal(350, pager.Bounds.Right);
        pager.IsVisible = false;
        Layout(350);
        Assert.Equal(34, bar.Bounds.Height);
    }

    [AvaloniaFact]
    public void ArrowKeysFollowSidebarOrderAcrossGroups()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "nav"), true);
            db.Save(new(0, "A", "", new("10.0.0.0/24")));
            db.Save(new(0, "B", "", new("10.1.0.0/24")));
            using var vm = new Workspace(db);
            var window = new MainWindow(vm);
            window.Show();
            try
            {
                var first = window.GetLogicalDescendants().OfType<Button>()
                    .Single(b => b.Content is TextBlock { Text: "10.0.0.0/24" });
                first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(first.IsFocused);
                window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
                Assert.Equal("B", vm.Current!.Folder);
                window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
                Assert.Equal("A", vm.Current!.Folder);
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [AvaloniaFact]
    public void LastPreviewColumnSupportsDragAndDoubleClick()
    {
        var dir = Directory.CreateTempSubdirectory();
        var window = new Window { Width = 720, Height = 350 };
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "db"), true);
            db.Save(new(0, "A", "Lab", new("10.0.0.0/24")));
            var file = Path.Combine(dir.FullName, "test.xlsx");
            AddressExport.Save(file, db);
            var table = MainWindow.PreviewTable(WorkbookImport.Read(file));
            window.Content = table;
            window.Show();
            window.UpdateLayout();
            Assert.Equal(4, table.Columns.Count);
            var column = table.Columns[3];
            var header = table.GetVisualDescendants().OfType<DataGridColumnHeader>()
                .Single(h => Equals(h.Content, column.Header));
            Point Edge() => header.TranslatePoint(new Point(header.Bounds.Width - 7, 12), window)!.Value;
            var start = Edge();
            var end = new Point(start.X + 42, start.Y);
            var width = column.ActualWidth;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            window.UpdateLayout();
            Assert.Equal(width + 42, column.ActualWidth, 1);
            var edge = Edge();
            for (int i = 0; i < 2; i++)
            {
                window.MouseDown(edge, MouseButton.Left);
                window.MouseUp(edge, MouseButton.Left);
            }
            window.UpdateLayout();
            Assert.True(column.ActualWidth < width + 42);
        }
        finally { window.Close(); dir.Delete(true); }
    }

    [AvaloniaFact]
    public void EditMatrixAndSwitchToTable()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "ui.subnetly"), true);
            db.Save(new Subnet(0, "A", "Test", new("192.168.0.0/24"), Notes: "Office devices"));
            var net = db.Subnets().Single();
            db.Save(net, new Entry(net.Net.Start + 6, State.DHCP, Mac: "00000c000001"));
            db.Save(net, new Entry(net.Net.Start + 7, State.Reserved));
            using var vm = new Workspace(db);
            var window = new MainWindow(vm);
            window.Show();
            Assert.Equal($"[{Texts.T("AutoSave")}] ui.subnetly", window.Title);
            var bar = Assert.Single(window.GetVisualDescendants().OfType<AddressStatusBar>());
            Assert.DoesNotContain(bar.GetVisualDescendants().OfType<TextBlock>(),
                t => t.Text?.Contains(Texts.T("AutoSave")) == true || t.Text?.Contains("ui.subnetly") == true);
            IEnumerable<T> Controls<T>() => window.GetLogicalDescendants().OfType<T>();
            void Click(string key) => Controls<Button>().Single(b => Equals(b.Content, Texts.T(key)))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var arrows = Controls<Button>().Where(b => b.Content is PathIcon && b.Flyout == null).ToArray();
            Assert.Equal(2, arrows.Length);
            Assert.All(arrows, b => Assert.True(!b.IsEnabled && b.Opacity < 0.5));
            var actionsMenu = Controls<Button>().Single(b => Equals(ToolTip.GetTip(b), Texts.T("SubnetActions")));
            Assert.Equal(2, Assert.IsType<MenuFlyout>(actionsMenu.Flyout).Items.Count);
            var details = Controls<Button>().Single(b => Equals(b.Content, Texts.T("SubnetDetails")));
            Assert.True(Controls<SelectableTextBlock>().Single(b => b.Text == "192.168.0.0/24    Office devices").IsEffectivelyVisible);
            var facts = Assert.IsType<WrapPanel>(details.Parent); facts.Width = 1250;
            window.UpdateLayout();
            Assert.False(details.IsVisible);
            facts.Width = 250;
            window.UpdateLayout();
            Assert.True(details.IsVisible);
            Click("SubnetDetails");
            Click("LessDetails");
            facts.Width = double.NaN;
            window.UpdateLayout();
            var files = Controls<Button>().Single(b => Equals(b.Content, Texts.T("Data")));
            var menu = Assert.IsType<MenuFlyout>(files.Flyout);
            Assert.Equal(3, menu.Items.OfType<Separator>().Count());
            foreach (var key in new[] { "SaveAs", "Excel", "Export", "ReadExcel" })
                Assert.Contains(menu.Items.OfType<MenuItem>(), item => item.IsEnabled && Equals(item.Header, Texts.T(key)));
            Assert.Contains(menu.Items.OfType<MenuItem>(), item => item.IsEnabled &&
                Equals(item.Header, Texts.T(OperatingSystem.IsMacOS() ? "Finder" : "Reveal")));
            var toolbox = Assert.IsType<MenuFlyout>(Controls<Button>().Single(b => Equals(b.Content, Texts.T("Tools"))).Flyout);
            Assert.Contains(toolbox.Items.OfType<MenuItem>(), item => Equals(item.Header, Texts.T("Discover")) && item.InputGesture?.Key == Key.D);
            Assert.DoesNotContain(Controls<Button>(), b => Equals(b.Content, Texts.T("Discover")));
            var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            void Press(PhysicalKey key, RawInputModifiers extra = RawInputModifiers.None)
            {
                window.KeyPressQwerty(key, modifier | extra);
                window.KeyReleaseQwerty(key, modifier | extra);
            }
            Assert.True(vm.Table);
            Assert.Single(Controls<DataGrid>());
            (double? Left, double? Right) HeaderEdges()
            {
                var search = Controls<TextBox>().Single(b => b.Watermark == Texts.T("Search"));
                var more = Controls<Button>().Single(b => Equals(ToolTip.GetTip(b), Texts.T("SubnetActions")));
                return (search.TranslatePoint(default, window)?.X, more.TranslatePoint(default, window)?.X);
            }
            var edges = HeaderEdges();
            Click("Grid");
            window.UpdateLayout();
            Assert.Equal(edges, HeaderEdges());
            var grid = Controls<Grid>().Single(g => g.ColumnDefinitions.Count == 16);
            Assert.Equal(256, grid.Children.Count);
            void ClickCell(int index)
            {
                var point = grid.Children[index].TranslatePoint(new Point(10, 10), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                window.UpdateLayout();
                Assert.Contains(Controls<TextBlock>(), b => b.Text == $"192.168.0.{index}");
            }
            ClickCell(0);
            Assert.DoesNotContain(Controls<Button>(), b => Equals(b.Content, Texts.T("Save")));
            Controls<Button>().Single(b => Equals(ToolTip.GetTip(b), Texts.T("Close")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            ClickCell(5);
            Assert.Contains(Controls<Button>(), b => Equals(b.Content, Texts.T("Save")));
            var draft = Controls<TextBox>().First(b => b.IsVisible && b.Watermark == null && b.Text == "");
            draft.Text = "001122334455";
            ClickCell(5);
            Assert.Contains(draft, Controls<TextBox>());
            Assert.False(string.IsNullOrEmpty(draft.Text));
            draft.Text = "";
            var splitter = Controls<Border>().Single(b => Equals(ToolTip.GetTip(b), Texts.T("ResizeEditor")));
            var editor = Assert.IsType<DockPanel>(splitter.Parent);
            Assert.Contains(Controls<Button>(), b => Equals(ToolTip.GetTip(b), Texts.T("Close")));
            var actions = Controls<Grid>().Single(g => g.ColumnDefinitions.Count == 3 && g.Children.OfType<Button>().Count() == 3);
            Assert.Equal(new[] { "Save", "Release", "Close" }.Select(Texts.T), actions.Children.OfType<Button>().Select(b => b.Content));
            double originalWidth = editor.Width;
            var splitterPoint = splitter.TranslatePoint(new Point(3, 20), window)!.Value;
            var targetPoint = new Point(splitterPoint.X - 70, splitterPoint.Y);
            window.MouseDown(splitterPoint, MouseButton.Left);
            window.MouseMove(targetPoint, RawInputModifiers.LeftMouseButton);
            window.MouseUp(targetPoint, MouseButton.Left);
            Assert.Equal(originalWidth + 70, editor.Width, 1);
            Controls<TextBox>().Where(b => b.IsVisible && b.Watermark == null && b.Text == "").ElementAt(1).Text = "printer";
            Press(PhysicalKey.S);
            Assert.Contains(Controls<TextBox>(), box => box.Text == "printer");
            Click("Release");
            Assert.Empty(db.Entries(net, net.Net.Start + 5, net.Net.Start + 5));
            Assert.DoesNotContain(Controls<TextBox>(), box => box.Text == "printer");
            Controls<TextBox>().Where(b => b.IsVisible && b.Watermark == null && b.Text == "").ElementAt(1).Text = "printer";
            Click("Save");
            Assert.True(arrows[0].IsEnabled);
            Assert.False(arrows[1].IsEnabled);
            Assert.Equal("printer", Assert.Single(db.Entries(vm.Current!, net.Net.Start + 5, net.Net.Start + 5)).Host);
            Press(PhysicalKey.Z);
            Assert.Empty(db.Entries(vm.Current!, net.Net.Start + 5, net.Net.Start + 5));
            Press(PhysicalKey.Z, RawInputModifiers.Shift);
            Assert.Equal("printer", Assert.Single(db.Entries(vm.Current!, net.Net.Start + 5, net.Net.Start + 5)).Host);
            Press(PhysicalKey.Digit2);
            Assert.True(vm.Table);
            window.UpdateLayout();
            var table = Controls<DataGrid>().Single();
            Assert.Equal(1, table.FrozenColumnCount);
            Assert.True(table.CanUserResizeColumns);
            var macCell = table.GetVisualDescendants().OfType<DataGridRow>()
                .Select(row => table.Columns[1].GetCellContent(row)).OfType<TextBlock>()
                .First(text => text.Text == "00:00:0C:00:00:01");
            Assert.Contains("Cisco", Assert.IsType<string>(ToolTip.GetTip(macCell)));
            var ipColumn = table.Columns[0];
            var divider = table.GetVisualDescendants().OfType<DataGridColumnHeader>()
                .Single(h => ReferenceEquals(h.Content, ipColumn.Header));
            var edge = divider.TranslatePoint(new Point(divider.Bounds.Width - 5, 10), window)!.Value;
            for (int i = 0; i < 2; i++)
            {
                window.MouseDown(edge, MouseButton.Left);
                window.MouseUp(edge, MouseButton.Left);
            }
            window.UpdateLayout();
            var cellText = table.GetVisualDescendants().OfType<DataGridRow>()
                .Select(row => ipColumn.GetCellContent(row)).OfType<DockPanel>().First().Children.OfType<TextBlock>().Single();
            var measure = new TextBlock { FontSize = cellText.FontSize, FontFamily = cellText.FontFamily, Text = "192.168.0.123" };
            measure.Measure(Size.Infinity);
            Assert.True(cellText.Bounds.Width >= measure.DesiredSize.Width);
            Assert.Equal(6, table.Columns.Count);
            Assert.Equal(Texts.T("Mac"), Assert.IsType<TextBlock>(table.Columns[1].Header).Text);
            var hostColumn = table.Columns[2];
            var hostHeader = table.GetVisualDescendants().OfType<DataGridColumnHeader>()
                .Single(h => ReferenceEquals(h.Content, hostColumn.Header));
            var pin = Assert.IsType<MenuItem>(Assert.IsType<ContextMenu>(hostHeader.ContextMenu).Items[0]);
            pin.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(2, table.FrozenColumnCount);
            pin.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(1, table.FrozenColumnCount);
            var rows = table.ItemsSource.Cast<MainWindow.AddressRow>().ToArray();
            Assert.Equal(256, rows.Length);
            Click("Column");
            var filter = Controls<TextBox>().Single(b => b.Watermark == Texts.T("Column"));
            filter.Text = "printer";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Single(table.ItemsSource.Cast<MainWindow.AddressRow>());
            filter.Text = "";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Click("Column");
            table.ScrollIntoView(rows[130], table.Columns[0]);
            window.UpdateLayout();
            DataGridRow Visible() => table.GetVisualDescendants().OfType<DataGridRow>().First(t => t.TranslatePoint(default, window)?.Y is > 400 and < 520);
            var visible = Visible();
            var before = visible.DataContext;
            var target = visible.TranslatePoint(new Point(3, 3), window)!.Value;
            window.MouseDown(target, Avalonia.Input.MouseButton.Left);
            window.MouseUp(target, Avalonia.Input.MouseButton.Left);
            Assert.DoesNotContain(Controls<Button>(), b => Equals(b.Content, Texts.T("Save")));
            window.MouseDown(target, MouseButton.Left);
            window.MouseUp(target, MouseButton.Left);
            window.UpdateLayout();
            var hostPoint = hostColumn.GetCellContent(Visible())!.TranslatePoint(new Point(5, 5), window)!.Value;
            window.MouseDown(hostPoint, MouseButton.Left);
            window.MouseUp(hostPoint, MouseButton.Left);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var inputs = Controls<TextBox>().Where(b => b.IsVisible && b.Watermark == null && b.Text == "").ToList();
            Assert.True(inputs[1].IsFocused);
            Click("Save");
            window.UpdateLayout();
            Assert.Same(before, Visible().DataContext);
            Assert.Contains(Controls<Button>(), b => Equals(b.Content, Texts.T("Save")));
            table.SelectedItems.Clear();
            table.SelectedItems.Add(rows[5]);
            table.SelectedItems.Add(rows[6]);
            Assert.Equal(2, table.SelectedItems.Count);
            var release = Controls<Button>().Single(b => Equals(b.Content, Texts.T("Batch") + " (2)"));
            release.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var confirm = window.OwnedWindows.Single();
            confirm.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, Texts.T("Release"))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(net.Net.Start + 7, Assert.Single(db.Entries(net)).Address);
            Press(PhysicalKey.Z);
            Assert.Equal(3, db.Entries(net).Count());
            Press(PhysicalKey.W);
            window.UpdateLayout();
            var settings = Controls<Button>().Single(b => Equals(b.Content, Texts.T("Settings")));
            Assert.True(settings.TranslatePoint(default, window)!.Value.Y > window.Bounds.Height - 75);
            Assert.False(vm.IsOpen);
            Assert.Equal("Subnetly", window.Title);
            window.Close();
        }
        finally { dir.Delete(true); }
    }
}

public class DragTests
{
    [AvaloniaFact]
    public void OrderChangesVisiblyBeforePointerRelease()
    {
        var items = new List<string> { "A", "B", "C" };
        var list = MainWindow.ReorderList(items, name => new TextBlock { Text = name });
        var window = new Window { Width = 400, Height = 350, Content = list };
        window.Show();
        try
        {
            window.UpdateLayout();
            var handles = window.GetLogicalDescendants().OfType<Border>()
                .Where(b => Equals(ToolTip.GetTip(b), Texts.T("Drag"))).ToList();
            Point At(int i) => handles[i].TranslatePoint(new Point(8, 10), window)!.Value;
            var target = At(1);
            window.MouseDown(At(0), MouseButton.Left);
            window.MouseMove(target, RawInputModifiers.LeftMouseButton);
            Assert.Equal(new[] { "B", "A", "C" }, items);
            window.UpdateLayout();
            Assert.True(At(1).Y < At(0).Y);
            window.MouseUp(target, MouseButton.Left);
        }
        finally { window.Close(); }
    }
}

public class DocumentTests
{
    [Fact]
    public void ShellArgumentsPreserveSpacesAndIgnoreOtherFiles()
    {
        var path = Path.GetFullPath("My folder/办公网络.SUBNETLY");
        Assert.Equal(path, App.DocumentPath(["unrelated.xlsx", path]));
        Assert.Null(App.DocumentPath(["other.txt"]));
        Assert.Null(App.DocumentPath(null));
    }
}
