using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Threading;

namespace Subnetly.Tests;

public class TableEditingTests
{
    sealed class Sheet : IDisposable
    {
        readonly DirectoryInfo dir = Directory.CreateTempSubdirectory();
        internal Store Db { get; }
        internal Window Window { get; }
        internal Subnet Subnet { get; }
        internal DataGrid Table => Window.GetVisualDescendants().OfType<DataGrid>().Single();
        internal Sheet()
        {
            Db = new Store(Path.Combine(dir.FullName, "table.subnetly"), true);
            Db.Save(new Subnet(0, "A", "Test", new("10.0.0.0/24")));
            Subnet = Db.Subnets().Single();
            Db.Define(new("Type", ["EV", "AP"]));
            Db.Save(Subnet, new Entry(Subnet.Net.Start + 2, State.Assigned, "EV-02", Port: "GE2"));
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
