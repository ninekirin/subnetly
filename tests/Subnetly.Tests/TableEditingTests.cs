using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Avalonia.Threading;

namespace Subnetly.Tests;

public partial class TableEditingTests
{
    sealed class Sheet : IDisposable
    {
        readonly DirectoryInfo dir = Directory.CreateTempSubdirectory();
        internal Store Db { get; }
        internal Window Window { get; }
        internal Subnet Subnet { get; }
        internal DataGrid Table => Window.GetVisualDescendants().OfType<DataGrid>().Single();
        internal Sheet(Action<Store, Subnet>? seed = null)
        {
            Db = new Store(Path.Combine(dir.FullName, "table.subnetly"), true);
            Db.Save(new Subnet(0, "A", "Test", new("10.0.0.0/24")));
            Subnet = Db.Subnets().Single();
            Db.Define(new("Type", ["EV", "AP"]));
            Db.Save(Subnet, new Entry(Subnet.Net.Start + 2, State.Assigned, "EV-02", Port: "GE2"));
            seed?.Invoke(Db, Subnet);
            Window = new MainWindow(new Workspace(Db));
            Window.Show();
            Window.UpdateLayout();
        }

        internal Point At(int row, int column)
        {
            var target = Table.GetVisualDescendants().OfType<DataGridRow>().First(r =>
                r.DataContext is MainWindow.AddressRow a && a.Item.Address == Subnet.Net.Start + row);
            return Table.Columns[column].GetCellContent(target)!.TranslatePoint(new(6, 10), Window)!.Value;
        }
        internal void Click(int row, int column)
        {
            var p = At(row, column);
            Window.MouseDown(p, MouseButton.Left);
            Window.MouseUp(p, MouseButton.Left);
            Flush();
        }
        internal void Drag(int fromRow, int fromColumn, int toRow, int toColumn)
        {
            var start = At(fromRow, fromColumn);
            var end = At(toRow, toColumn);
            Window.MouseDown(start, MouseButton.Left);
            Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            Window.MouseUp(end, MouseButton.Left);
            Flush();
        }
        internal static void Flush() => Dispatcher.UIThread.RunJobs();
        internal void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, modifiers);
            Window.KeyReleaseQwerty(key, modifiers);
            Flush();
        }

        public void Dispose()
        {
            Window.Close();
            Db.Dispose();
            dir.Delete(true);
        }
    }

    static readonly RawInputModifiers Modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    [AvaloniaFact]
    public void ReleaseCountsEachSavedIpInTheRectangleOnceAndUndoesTheWholeBatch()
    {
        using var sheet = new Sheet((db, subnet) =>
        {
            db.Save(subnet, new Entry(subnet.Net.Start + 4, State.Reserved));
            db.Save(subnet, new Entry(subnet.Net.Start + 6, Description: "Outside"));
        });
        var before = sheet.Db.Entries(sheet.Subnet).ToArray();
        sheet.Drag(2, 1, 5, 3);
        var release = sheet.Window.GetVisualDescendants().OfType<Button>()
            .Single(b => Equals(b.Content, Texts.T("Batch") + " (2)"));
        Assert.True(release.IsEnabled);
        sheet.Press(PhysicalKey.ArrowUp, RawInputModifiers.Shift);
        sheet.Press(PhysicalKey.ArrowUp, RawInputModifiers.Shift);
        Assert.Equal(Texts.T("Batch") + " (1)", release.Content);
        sheet.Press(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        Assert.Equal(Texts.T("Batch") + " (2)", release.Content);
        release.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var confirm = sheet.Window.OwnedWindows.Single();
        Assert.Equal(before, sheet.Db.Entries(sheet.Subnet));
        confirm.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, Texts.T("Release")))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("Outside", Assert.Single(sheet.Db.Entries(sheet.Subnet)).Description);
        Assert.False(release.IsEnabled);
        sheet.Press(PhysicalKey.Z, Modifier);
        Assert.Equal(before, sheet.Db.Entries(sheet.Subnet));
    }

    [AvaloniaFact]
    public void BackspaceClearsOnlyDraggedCellsAndUndoesAndRedoesAsOneEdit()
    {
        using var sheet = new Sheet((db, subnet) =>
        {
            db.Save(subnet, new Entry(subnet.Net.Start + 4, State.DHCP, "AP", "02:00:00:00:00:04",
                "Keep", "GE4", Entry.Pack(new() { ["Type"] = "AP" })));
            db.Save(subnet, new Entry(subnet.Net.Start + 5, State.Assigned, "Outside"));
        });
        var before = sheet.Db.Entries(sheet.Subnet).ToArray();
        sheet.Drag(4, 2, 0, 0);
        sheet.Press(PhysicalKey.Backspace);
        Entry[] after = [before[0] with { Host = "" }, before[1] with { Mac = "", Host = "" }, before[2]];
        Assert.Equal(after, sheet.Db.Entries(sheet.Subnet));
        sheet.Press(PhysicalKey.Backspace);
        sheet.Press(PhysicalKey.Z, Modifier);
        Assert.Equal(before, sheet.Db.Entries(sheet.Subnet));
        Assert.False(sheet.Db.CanUndo);
        sheet.Press(PhysicalKey.Z, Modifier | RawInputModifiers.Shift);
        Assert.Equal(after, sheet.Db.Entries(sheet.Subnet));
    }

    [AvaloniaFact]
    public void BackspaceClearsStatusAndCustomFieldsOnlyOnVisibleRows()
    {
        using var sheet = new Sheet((db, subnet) =>
        {
            db.Save(subnet, new Entry(subnet.Net.Start + 3, State.Assigned, "Hidden", Port: "GE3"));
            db.Save(subnet, new Entry(subnet.Net.Start + 4, State.Reserved, "EV-04", Description: "Test",
                Extra: Entry.Pack(new() { ["Type"] = "EV" })));
        });
        sheet.Window.Width = 1600;
        sheet.Window.UpdateLayout();
        sheet.Window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Texts.T("Column")))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        sheet.Window.UpdateLayout();
        sheet.Window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Watermark == Texts.T("Column")).Text = "EV";
        Sheet.Flush();
        sheet.Window.UpdateLayout();
        sheet.Drag(2, 3, 4, 6);
        sheet.Press(PhysicalKey.Backspace);
        Assert.Equal(new Entry[] {
            new(sheet.Subnet.Net.Start + 2, Host: "EV-02"),
            new(sheet.Subnet.Net.Start + 3, State.Assigned, "Hidden", Port: "GE3"),
            new(sheet.Subnet.Net.Start + 4, Host: "EV-04")
        }, sheet.Db.Entries(sheet.Subnet));
    }

    [AvaloniaFact]
    public void BackspaceOnCompactRowsRemovesEmptyRecordsWithoutClearingTheNextRow()
    {
        using var sheet = new Sheet((db, subnet) =>
        {
            db.Save(subnet, new Entry(subnet.Net.Start + 8, State.Assigned, "EV-08"));
            db.Save(subnet, new Entry(subnet.Net.Start + 12, State.Assigned, "Keep"));
        });
        sheet.Window.GetVisualDescendants().OfType<CheckBox>()
            .Single(b => Equals(b.Content, Texts.T("HideAvailable"))).IsChecked = true;
        Sheet.Flush();
        sheet.Window.UpdateLayout();
        sheet.Drag(2, 2, 8, 4);
        sheet.Press(PhysicalKey.Backspace);
        sheet.Press(PhysicalKey.Backspace);
        Assert.Equal("Keep", Assert.Single(sheet.Db.Entries(sheet.Subnet)).Host);
        Assert.Equal("Keep", Assert.Single(sheet.Table.ItemsSource.Cast<MainWindow.AddressRow>()).Item.Host);
        sheet.Press(PhysicalKey.Z, Modifier);
        Assert.Equal(3, sheet.Db.Entries(sheet.Subnet).Count());
    }

    [AvaloniaFact]
    public void BackspaceKeepsInspectorDraftsInUnselectedFields()
    {
        using var sheet = new Sheet();
        sheet.Click(2, 2);
        sheet.Click(2, 2);
        sheet.Window.UpdateLayout();
        TextBox Field(string text) => sheet.Window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Text == text);
        Field("GE2").Text = "draft";
        sheet.Drag(2, 2, 4, 2);
        sheet.Press(PhysicalKey.Backspace);
        sheet.Window.UpdateLayout();
        Assert.Equal(new Entry(sheet.Subnet.Net.Start + 2, State.Assigned, Port: "GE2"), Assert.Single(sheet.Db.Entries(sheet.Subnet)));
        Assert.Equal("draft", Field("draft").Text);
        Assert.DoesNotContain(sheet.Window.GetVisualDescendants().OfType<TextBox>(), t => t.Text == "EV-02");
    }

    [AvaloniaFact]
    public void BackspaceIgnoresIpOnlyRangesAndLetsTextEditorsHandleDeletion()
    {
        using var sheet = new Sheet();
        sheet.Drag(1, 0, 3, 0);
        sheet.Press(PhysicalKey.Backspace);
        Assert.False(sheet.Db.CanUndo);
        sheet.Click(2, 2);
        sheet.Press(PhysicalKey.F2);
        var editor = Assert.Single(sheet.Table.GetVisualDescendants().OfType<TextBox>());
        editor.SelectionStart = editor.SelectionEnd = editor.CaretIndex = 5;
        sheet.Press(PhysicalKey.Backspace);
        Assert.Equal("EV-0", editor.Text);
        Assert.Equal("EV-02", Assert.Single(sheet.Db.Entries(sheet.Subnet)).Host);
        Assert.False(sheet.Db.CanUndo);
        sheet.Press(PhysicalKey.Escape);
    }

    [AvaloniaFact]
    public async Task TableActionsCopyTheCellOrItsAddressAndDisableIpForRanges()
    {
        using var sheet = new Sheet();
        var window = sheet.Window;
        var clipboard = window.Clipboard!;
        var buttons = window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
        Button Find(string key) => buttons.Single(b => Equals(b.Content, Texts.T(key)));
        var cells = Find("CopyCells");
        var headers = Find("CopyHeaders");
        var ip = Find("Copy");
        var details = Find("CopyProperties");
        void Check(bool any, bool single)
        {
            Assert.Equal(any, cells.IsEnabled);
            Assert.Equal(any, headers.IsEnabled);
            Assert.Equal(single, ip.IsEnabled);
            Assert.Equal(single, details.IsEnabled);
        }
        async Task<string?> Copy(Button button)
        {
            var table = sheet.Table;
            var selected = table.SelectedItem;
            var column = table.CurrentColumn;
            var point = button.TranslatePoint(new(10, 10), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Sheet.Flush();
            Assert.Same(selected, table.SelectedItem);
            Assert.Same(column, table.CurrentColumn);
            Assert.True(table.IsKeyboardFocusWithin, $"Focus after {button.Content}: {window.FocusManager!.GetFocusedElement()}");
            return await clipboard.TryGetTextAsync();
        }

        Check(false, false);
        sheet.Click(2, 2);
        Check(true, true);
        Assert.Equal("EV-02", await Copy(cells));
        Assert.Equal(Texts.T("Host") + Environment.NewLine + "EV-02", await Copy(headers));
        Assert.Equal("10.0.0.2", await Copy(ip));
        var row = Assert.Single(sheet.Db.Entries(sheet.Subnet));
        Assert.Equal(AddressProperties.ClipboardText(row, Texts.T("Assigned"), sheet.Db.Parameters()), await Copy(details));
        sheet.Press(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Check(true, false);
        Assert.Equal($"EV-02\t{Texts.T("Assigned")}", await Copy(cells));
        sheet.Press(PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
        Check(true, true);

        var start = sheet.At(2, 2);
        var end = sheet.At(2, 3);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        Sheet.Flush();
        Check(true, false);
        Assert.Equal($"EV-02\t{Texts.T("Assigned")}", await Copy(cells));
        sheet.Click(3, 2);
        Check(true, true);
        sheet.Press(PhysicalKey.ArrowUp, RawInputModifiers.Shift);
        Check(true, false);
        Assert.Equal($"{Texts.T("Host")}{Environment.NewLine}EV-02{Environment.NewLine}", await Copy(headers));
        sheet.Click(3, 0);
        Check(true, true);
        Assert.Equal("10.0.0.3", await Copy(ip));
        sheet.Click(2, 2);
        sheet.Press(PhysicalKey.A, Modifier);
        Check(true, false);
        Assert.Equal(256, (await Copy(cells))!.Split(Environment.NewLine).Length);
        sheet.Click(3, 2);
        Check(true, true);
        sheet.Table.SelectedItems.Clear();
        Check(false, false);
        Assert.False(sheet.Db.CanUndo);
    }

    [AvaloniaFact]
    public async Task DragPastRightEdgeScrollsAcrossFrozenGridUntilRelease()
    {
        using var sheet = new Sheet();
        var table = sheet.Table;
        foreach (var column in table.Columns) column.Width = new DataGridLength(240);
        sheet.Window.UpdateLayout();
        var start = sheet.At(2, 0);
        var beyond = new Point(table.TranslatePoint(new(table.Bounds.Width, 0), sheet.Window)!.Value.X + 12, start.Y);
        var bar = table.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>()
            .Single(b => b.Orientation == Avalonia.Layout.Orientation.Horizontal);
        Assert.True(bar.Maximum > 0);
        sheet.Window.MouseDown(start, MouseButton.Left);
        sheet.Window.MouseMove(beyond);
        for (int i = 0; i < 40 && bar.Value < 280; i++) await Task.Delay(40);
        Assert.True(bar.Value >= 280, $"Scroll offset: {bar.Value}");
        sheet.Window.MouseUp(beyond, MouseButton.Left);
        Sheet.Flush();
        var offset = bar.Value;
        await Task.Delay(120);
        Assert.Equal(offset, bar.Value);
        Assert.Equal(start.X, sheet.At(2, 0).X);
        sheet.Press(PhysicalKey.C, Modifier);
        var copied = await sheet.Window.Clipboard!.TryGetTextAsync();
        Assert.StartsWith($"10.0.0.2\t\tEV-02\t{Texts.T("Assigned")}\tGE2", copied);
    }

    [AvaloniaFact]
    public async Task SelectAllReplacesThePreviousCellOrRectangleAndCopiesTheDisplayedPage()
    {
        using var sheet = new Sheet();
        var table = sheet.Table;
        var rows = table.ItemsSource.Cast<MainWindow.AddressRow>().ToArray();
        var clipboard = sheet.Window.Clipboard!;
        sheet.Click(2, 2);
        sheet.Press(PhysicalKey.A, Modifier);
        sheet.Press(PhysicalKey.C, Modifier);
        var lines = (await clipboard.TryGetTextAsync())!.Split(Environment.NewLine);
        Assert.Equal(256, lines.Length);
        Assert.Equal(rows[2].Cells, lines[2].Split('\t'));
        Assert.Equal(rows[255].Cells, lines[^1].Split('\t'));
        Assert.Equal(256, table.SelectedItems.Count);

        var from = sheet.At(2, 2);
        var to = sheet.At(3, 3);
        sheet.Window.MouseDown(from, MouseButton.Left);
        sheet.Window.MouseMove(to);
        sheet.Window.MouseUp(to, MouseButton.Left);
        Sheet.Flush();
        Assert.True(table.IsKeyboardFocusWithin, $"Focus {sheet.Window.FocusManager!.GetFocusedElement()} selected={table.SelectedItems.Count}");
        Assert.Single(table.SelectedItems.Cast<object>());
        Assert.Equal(2, rows[2].Highlights.Count(b => b != Avalonia.Media.Brushes.Transparent));
        sheet.Press(PhysicalKey.C, Modifier);
        Assert.Equal($"EV-02\t{Texts.T("Assigned")}{Environment.NewLine}\t{Texts.T("Available")}", await clipboard.TryGetTextAsync());
        Assert.Equal(Avalonia.Media.Brushes.Transparent, rows[0].Highlights[0]);

        sheet.Press(PhysicalKey.A, Modifier);
        sheet.Press(PhysicalKey.C, Modifier);
        Assert.Equal(lines, (await clipboard.TryGetTextAsync())!.Split(Environment.NewLine));
        Assert.All(rows, row => Assert.All(row.Highlights, brush => Assert.NotEqual(Avalonia.Media.Brushes.Transparent, brush)));

        table.ItemsSource = new[] { rows[2] };
        table.Columns[2].DisplayIndex = 1;
        Sheet.Flush();
        sheet.Click(2, 2);
        sheet.Press(PhysicalKey.A, Modifier);
        sheet.Press(PhysicalKey.C, Modifier);
        Assert.Equal($"10.0.0.2\tEV-02\t\t{Texts.T("Assigned")}\tGE2\t\t", await clipboard.TryGetTextAsync());
    }

    [AvaloniaFact]
    public async Task DragCopiesOnlyRectangularCellsWithOptionalHeaders()
    {
        using var sheet = new Sheet();
        var start = sheet.At(3, 4);
        var end = sheet.At(2, 2);
        sheet.Window.MouseDown(start, MouseButton.Left);
        sheet.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        sheet.Window.MouseUp(end, MouseButton.Left);
        Sheet.Flush();
        sheet.Press(PhysicalKey.C, Modifier);
        var text = $"EV-02\t{Texts.T("Assigned")}\tGE2{Environment.NewLine}\t{Texts.T("Available")}\t";
        var clipboard = sheet.Window.Clipboard!;
        Assert.Equal(text, await clipboard.TryGetTextAsync());
        var row = sheet.Table.ItemsSource.Cast<MainWindow.AddressRow>().ElementAt(2);
        Assert.NotNull(row.Highlights[3]);
        Assert.Equal(Avalonia.Media.Brushes.Transparent, row.Highlights[1]);
        sheet.Press(PhysicalKey.C, Modifier | RawInputModifiers.Shift);
        Assert.Equal($"{Texts.T("Host")}\t{Texts.T("Status")}\t{Texts.T("Port")}{Environment.NewLine}{text}", await clipboard.TryGetTextAsync());
        sheet.Click(2, 2);
        sheet.Press(PhysicalKey.C, Modifier);
        Assert.Equal("EV-02", await clipboard.TryGetTextAsync());
        sheet.Press(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        sheet.Press(PhysicalKey.C, Modifier);
        Assert.Equal($"EV-02\t{Texts.T("Assigned")}", await clipboard.TryGetTextAsync());
    }

    [AvaloniaFact]
    public async Task DragWithoutButtonFlagsHighlightsAndCopiesThroughRelease()
    {
        using var sheet = new Sheet();
        var start = sheet.At(2, 0);
        var middle = sheet.At(3, 1);
        var end = sheet.At(4, 2);
        sheet.Window.MouseDown(start, MouseButton.Left);
        sheet.Window.MouseMove(middle);
        Sheet.Flush();
        var table = sheet.Table;
        var cell = table.Columns[1].GetCellContent(table.ItemsSource.Cast<object>().ElementAt(3))!
            .FindAncestorOfType<DataGridCell>()!;
        Assert.NotEqual(Avalonia.Media.Brushes.Transparent, cell.Background);
        sheet.Window.MouseUp(end, MouseButton.Left);
        sheet.Window.MouseMove(sheet.At(5, 3));
        sheet.Press(PhysicalKey.C, Modifier);
        var expected = string.Join(Environment.NewLine, "10.0.0.2\t\tEV-02", "10.0.0.3\t\t", "10.0.0.4\t\t");
        Assert.Equal(expected, await sheet.Window.Clipboard!.TryGetTextAsync());
        sheet.Click(2, 2);
        Assert.Equal(Avalonia.Media.Brushes.Transparent, cell.Background);
    }

    [AvaloniaFact]
    public async Task DragBackToAnchorShrinksRangeAndClearsOldHighlights()
    {
        using var sheet = new Sheet();
        var start = sheet.At(2, 2);
        sheet.Window.MouseDown(start, MouseButton.Left);
        sheet.Window.MouseMove(sheet.At(5, 4));
        sheet.Window.MouseMove(sheet.At(3, 4));
        sheet.Window.MouseMove(start);
        sheet.Window.MouseUp(start, MouseButton.Left);
        sheet.Press(PhysicalKey.C, Modifier);
        Assert.Equal("EV-02", await sheet.Window.Clipboard!.TryGetTextAsync());
        var rows = sheet.Table.ItemsSource.Cast<MainWindow.AddressRow>().Take(6);
        Assert.Single(rows.SelectMany(r => r.Highlights), brush => brush != Avalonia.Media.Brushes.Transparent);
    }

    [AvaloniaFact]
    public async Task ShiftClickUsesDisplayedColumnsAndFilteredRows()
    {
        using var sheet = new Sheet();
        var table = sheet.Table;
        var rows = table.ItemsSource.Cast<MainWindow.AddressRow>().ToArray();
        table.ItemsSource = new[] { rows[2], rows[5] };
        table.Columns[2].DisplayIndex = 1;
        Sheet.Flush();
        sheet.Click(2, 0);
        var target = sheet.At(5, 2);
        sheet.Window.MouseDown(target, MouseButton.Left, RawInputModifiers.Shift);
        sheet.Window.MouseUp(target, MouseButton.Left, RawInputModifiers.Shift);
        sheet.Press(PhysicalKey.C, Modifier);
        Assert.Equal($"10.0.0.2\tEV-02{Environment.NewLine}10.0.0.5\t", await sheet.Window.Clipboard!.TryGetTextAsync());
    }

    [AvaloniaFact]
    public void StatusUsesChoicesAndTypedTextReplacesSelectedCell()
    {
        using var sheet = new Sheet();
        sheet.Click(2, 3);
        sheet.Press(PhysicalKey.F2);
        var editor = Assert.Single(sheet.Table.GetVisualDescendants().OfType<ComboBox>());
        editor.SelectedIndex = (int)State.DHCP;
        sheet.Press(PhysicalKey.Enter);
        Assert.Equal(State.DHCP, Assert.Single(sheet.Db.Entries(sheet.Subnet)).Status);
        sheet.Click(2, 2);
        sheet.Window.KeyTextInput("NEW");
        Sheet.Flush();
        Assert.Equal("NEW", Assert.Single(sheet.Table.GetVisualDescendants().OfType<TextBox>()).Text);
        sheet.Press(PhysicalKey.Enter);
        Assert.Equal("NEW", Assert.Single(sheet.Db.Entries(sheet.Subnet)).Host);
        sheet.Click(2, 0);
        sheet.Press(PhysicalKey.F2);
        Assert.Empty(sheet.Table.GetVisualDescendants().OfType<TextBox>());
    }

    [AvaloniaFact]
    public void DirectEditCommitsOrCancelsOneCell()
    {
        using var sheet = new Sheet();
        sheet.Click(2, 2);
        sheet.Press(PhysicalKey.F2);
        var editor = Assert.Single(sheet.Table.GetVisualDescendants().OfType<TextBox>());
        Assert.Equal("EV-02", editor.Text);
        editor.Text = "draft";
        sheet.Press(PhysicalKey.Escape);
        Assert.False(sheet.Db.CanUndo);
        sheet.Press(PhysicalKey.F2);
        editor = Assert.Single(sheet.Table.GetVisualDescendants().OfType<TextBox>());
        Assert.Equal("EV-02", editor.Text);
        editor.Text = "EV-002";
        sheet.Press(PhysicalKey.Enter);
        var saved = Assert.Single(sheet.Db.Entries(sheet.Subnet));
        Assert.Equal("EV-002", saved.Host);
        Assert.Equal("GE2", saved.Port);
        Assert.Equal(State.Assigned, saved.Status);
        sheet.Db.Step(false);
        Assert.Equal("EV-02", Assert.Single(sheet.Db.Entries(sheet.Subnet)).Host);
    }
}
