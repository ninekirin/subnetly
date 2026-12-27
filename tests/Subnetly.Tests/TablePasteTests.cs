using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using static Subnetly.Texts;

namespace Subnetly.Tests;

public partial class TableEditingTests
{
    [Fact]
    public void SpreadsheetRowsHandleQuotedTabsNewlinesAndBlankRows()
    {
        var cells = new[] { "a\tb", "A区\n1号桩", "a \"test\"", "" };
        var result = TablePaste.Parse(AddressProperties.Row(cells) + "\r\n\r\nnext\t\r\n");
        Assert.Equal(cells, result[0]);
        Assert.Equal([""], result[1]);
        Assert.Equal(["next", ""], result[2]);
        Assert.Equal(3, result.Count);
        Assert.Throws<FormatException>(() => TablePaste.Parse("\"broken"));
    }

    [AvaloniaFact]
    public void HeaderPasteMatchesIpAndPreservesOtherValuesAndOccupiedRows()
    {
        using var sheet = new Sheet();
        var db = sheet.Db;
        var fields = db.Parameters();
        var pasted = TablePaste.Parse("Type\tIP 地址\tMAC 地址\t主机名\t状态\t交换机端口\n" +
            "EV\t10.0.0.250\t0011.2233.44aa\tEV-250\t已分配\tGE250\n" +
            "EV\t10.0.0.2\t\tEV-new\t\t\nEV\t10.0.0.0\t\t\t\t");
        Assert.True(TablePaste.HasHeader(pasted[0], fields));
        TablePaste Preview(bool skip) => TablePaste.Preview(db, sheet.Subnet, fields, pasted, true, skip, [], []);
        var protectedPlan = Preview(true);
        Assert.Single(protectedPlan.Changes);
        Assert.Equal(2, protectedPlan.Skipped);
        var plan = Preview(false);
        Assert.Equal(2, plan.Changes.Count);
        Assert.Single(db.Entries(sheet.Subnet));
        plan.Apply(db, sheet.Subnet);
        var rows = db.Entries(sheet.Subnet).ToArray();
        Assert.Equal("EV-new", rows[0].Host);
        Assert.Equal("GE2", rows[0].Port);
        Assert.Equal("00:11:22:33:44:AA", rows[1].Mac);
        Assert.Equal(State.Assigned, rows[1].Status);
        Assert.Equal("EV", rows[1].Values()["Type"]);
        Assert.Empty(Preview(false).Changes);
        db.Step(false);
        Assert.Equal("EV-02", Assert.Single(db.Entries(sheet.Subnet)).Host);
        db.Step(true);
        Assert.Equal(2, db.Entries(sheet.Subnet).Count());
    }

    [AvaloniaFact]
    public void InvalidOrAmbiguousPasteDoesNotWriteAndPositionFollowsVisibleRows()
    {
        using var sheet = new Sheet();
        var fields = sheet.Db.Parameters();
        var net = sheet.Subnet.Net;
        TablePaste Preview(string text, bool header = true) => TablePaste.Preview(sheet.Db, sheet.Subnet, fields,
            TablePaste.Parse(text), header, false, [net.Start + 2, net.Start + 9], [2, 1]);
        foreach (var invalid in new[]
        {
            "IP\tHost\n10.0.0.2\tA\n10.0.0.2\tB",
            "IP\tHost\n10.0.0.8\tA\n10.0.1.2\tB",
            "IP\tHost\tHost\n10.0.0.2\tA\tB",
            "IP\tMAC\n10.0.0.2\tinvalid",
            "IP\tType\n10.0.0.2\tinvalid",
            "IP\tStatus\n10.0.0.2\tinvalid",
            "IP\tUnknown\n10.0.0.2\tx"
        }) Assert.Throws<FormatException>(() => Preview(invalid));
        Assert.Throws<FormatException>(() => Preview("a\nb\nc", false));
        Assert.Throws<FormatException>(() => Preview("a\tb\tc", false));
        var plan = Preview("\nEV-09\t001122334455", false);
        var item = Assert.Single(plan.Changes).After;
        Assert.Equal("10.0.0.9", item.IP);
        Assert.Equal("EV-09", item.Host);
        Assert.Equal("00:11:22:33:44:55", item.Mac);
        Assert.False(sheet.Db.CanUndo);
    }

    [AvaloniaFact]
    public async Task ExcelRoundTripWithoutHeadersUsesSelectionAndTextboxKeepsNormalPaste()
    {
        using var sheet = new Sheet();
        var table = sheet.Table;
        var clipboard = sheet.Window.Clipboard!;
        sheet.Click(2, 2);
        sheet.Press(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        sheet.Press(PhysicalKey.C, Modifier);
        Assert.Equal("EV-02" + Environment.NewLine, await clipboard.TryGetTextAsync());
        await clipboard.SetTextAsync("桩-01\r\n桩-02\r\n");
        sheet.Press(PhysicalKey.V, Modifier);
        var dialog = Assert.Single(sheet.Window.OwnedWindows);
        var apply = dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, T("Apply")));
        Assert.True(apply.IsEnabled);
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.Equal(["桩-01", "桩-02"], sheet.Db.Entries(sheet.Subnet).Select(e => e.Host));
        Assert.Same(table, sheet.Table);
        Assert.Equal("桩-02", table.ItemsSource.Cast<MainWindow.AddressRow>().ElementAt(3).Cells[2]);
        var search = sheet.Window.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Watermark == T("Search"));
        search.Focus();
        await clipboard.SetTextAsync("桩-01");
        sheet.Press(PhysicalKey.V, Modifier);
        Assert.Empty(sheet.Window.OwnedWindows);
        Assert.Equal("桩-01", search.Text);
    }

    [AvaloniaFact]
    public async Task PastePreviewHighlightsOnlyChangedCellsAfterNormalization()
    {
        using var sheet = new Sheet();
        var existing = Assert.Single(sheet.Db.Entries(sheet.Subnet));
        sheet.Db.Save(sheet.Subnet, existing with { Mac = "00:11:22:33:44:AA" });
        sheet.Click(2, 2);
        await sheet.Window.Clipboard!.SetTextAsync("Type\tIP\tHost\tPort\tMac\n" +
            "AP\t10.0.0.2\tAP-02\t\t0011.2233.44aa\n" +
            "\t10.0.0.3\t\tGE3\t");
        sheet.Press(PhysicalKey.V, Modifier);
        var dialog = Assert.Single(sheet.Window.OwnedWindows);
        var grid = Assert.Single(dialog.GetLogicalDescendants().OfType<DataGrid>());
        grid.SelectedIndex = 0;
        dialog.UpdateLayout();
        var rows = grid.ItemsSource.Cast<object>().ToArray();
        void Check(int row, int column, string value, bool changed)
        {
            var text = Assert.IsType<TextBlock>(grid.Columns[column].GetCellContent(rows[row]));
            var cell = text.FindAncestorOfType<DataGridCell>()!;
            Assert.Equal(value, text.Text);
            Assert.Equal(changed ? FontWeight.SemiBold : FontWeight.Normal, text.FontWeight);
            var brush = Assert.IsAssignableFrom<ISolidColorBrush>(cell.Background);
            Assert.Equal(changed, brush.Color.A * brush.Opacity > 0);
        }
        Check(0, 0, "10.0.0.2", false);
        Check(0, 1, "AP", true);
        Check(0, 2, "EV-02 → AP-02", true);
        Check(0, 3, "GE2", false);
        Check(0, 4, "00:11:22:33:44:AA", false);
        Check(1, 1, "", false);
        Check(1, 3, "GE3", true);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task ToolbarPastePreviewsClipboardInDraggedRangeOnlyInTableMode()
    {
        using var sheet = new Sheet();
        var window = sheet.Window;
        IEnumerable<Button> PasteButtons() => window.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && Equals(b.Content, T("PasteTitle")));
        var start = sheet.At(2, 2);
        var end = sheet.At(3, 2);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end);
        window.MouseUp(end, MouseButton.Left);
        Sheet.Flush();
        await window.Clipboard!.SetTextAsync("EV-102\r\nEV-103");
        var button = Assert.Single(PasteButtons());
        var point = button.TranslatePoint(new(10, 10), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Sheet.Flush();
        var dialog = Assert.Single(window.OwnedWindows);
        var preview = Assert.Single(dialog.GetLogicalDescendants().OfType<DataGrid>());
        Assert.Equal(2, preview.ItemsSource.Cast<object>().Count());
        Assert.Equal(T("Host"), preview.Columns[1].Header);
        dialog.Close();
        Sheet.Flush();
        Assert.False(sheet.Db.CanUndo);
        sheet.Press(PhysicalKey.Digit1, Modifier);
        Assert.Empty(PasteButtons());
    }

    [AvaloniaFact]
    public async Task PasteShortcutPreviewsThenAppliesOrCancels()
    {
        using var sheet = new Sheet();
        sheet.Click(2, 2);
        await sheet.Window.Clipboard!.SetTextAsync("EV-002\nEV-003");
        sheet.Press(PhysicalKey.V, Modifier);
        var dialog = Assert.Single(sheet.Window.OwnedWindows);
        var controls = dialog.GetLogicalDescendants();
        Assert.Single(controls.OfType<DataGrid>());
        Assert.False(sheet.Db.CanUndo);
        dialog.Close();
        Sheet.Flush();
        Assert.False(sheet.Db.CanUndo);
        sheet.Click(3, 2);
        await sheet.Window.Clipboard.SetTextAsync("IP\tHost\n10.0.0.2\tEV-02-B\n10.0.0.3\tEV-03-B");
        sheet.Press(PhysicalKey.V, Modifier);
        dialog = Assert.Single(sheet.Window.OwnedWindows);
        controls = dialog.GetLogicalDescendants();
        Assert.True(controls.OfType<CheckBox>().Single(b => Equals(b.Content, T("FirstHeader"))).IsChecked);
        var apply = controls.OfType<Button>().Single(b => Equals(b.Content, T("Apply")));
        Assert.True(apply.IsEnabled);
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.Equal(["EV-02-B", "EV-03-B"], sheet.Db.Entries(sheet.Subnet).Select(r => r.Host));
        Assert.Empty(sheet.Window.OwnedWindows);
    }
}
