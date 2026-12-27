using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Subnetly.Tests;

public partial class TableEditingTests
{
    [AvaloniaFact]
    public void UndoAndRedoKeepTheEditedCellAndBothScrollOffsets()
    {
        using var sheet = new Sheet();
        var table = sheet.Table;
        var rows = table.ItemsSource.Cast<MainWindow.AddressRow>().ToArray();
        foreach (var key in AddressProperties.Columns)
            sheet.Db.View.Widths["standard:" + key] = 235;
        sheet.Window.Width -= 10;
        sheet.Window.UpdateLayout();
        sheet.Click(2, 0);
        var col = table.Columns[5];
        table.ScrollIntoView(rows[155], col);
        sheet.Window.UpdateLayout();
        Sheet.Flush();
        sheet.Click(150, 5);
        Assert.Same(rows[150], table.SelectedItem);
        Assert.Same(col, table.CurrentColumn);
        sheet.Press(PhysicalKey.F2);
        Assert.Single(table.GetVisualDescendants().OfType<TextBox>()).Text = "EV-150";
        sheet.Press(PhysicalKey.Enter);
        var cell = sheet.At(150, 5);
        Assert.Equal("EV-150", rows[150].Cells[5]);
        Assert.All(table.GetVisualDescendants().OfType<ScrollBar>(), b => Assert.True(b.Value > 0));
        foreach (var redo in new[] { false, true })
        {
            sheet.Press(PhysicalKey.Z, redo ? Modifier | RawInputModifiers.Shift : Modifier);
            Assert.Same(table, sheet.Table);
            Assert.Equal(redo ? "EV-150" : "", rows[150].Cells[5]);
            Assert.Same(col, table.CurrentColumn);
            Assert.Same(rows[150], table.SelectedItem);
            Assert.Equal(cell, sheet.At(150, 5));
        }
    }

    [AvaloniaFact]
    public void HistoryKeepsTheViewportWhenAnAddressLeavesTheFilteredList()
    {
        using var sheet = new Sheet();
        var net = sheet.Subnet;
        for (var i = 3; i < 220; i++)
            sheet.Db.Save(net, new Entry(net.Net.Start + i, State.Assigned, $"EV-{i}"));
        var hide = sheet.Window.GetVisualDescendants().OfType<CheckBox>()
            .Single(c => Equals(c.Content, Texts.T("HideAvailable")));
        hide.IsChecked = true;
        Sheet.Flush();
        var table = sheet.Table;
        var rows = table.ItemsSource.Cast<MainWindow.AddressRow>().ToArray();
        table.ScrollIntoView(rows[165], table.Columns[2]);
        sheet.Window.UpdateLayout();
        sheet.Click(156, 2);
        var before = sheet.At(156, 2);
        sheet.Db.Change(() => sheet.Db.Save(net, new Entry(net.Net.Start + 120)));
        sheet.Db.Step(false);
        sheet.Press(PhysicalKey.Z, Modifier | RawInputModifiers.Shift);
        Assert.Same(table, sheet.Table);
        Assert.Equal(rows.Length - 1, table.ItemsSource.Cast<object>().Count());
        Assert.Equal(before, sheet.At(156, 2));
        sheet.Press(PhysicalKey.Z, Modifier);
        Assert.Equal(before, sheet.At(156, 2));
        Assert.Same(rows[154], table.SelectedItem);
    }
}
