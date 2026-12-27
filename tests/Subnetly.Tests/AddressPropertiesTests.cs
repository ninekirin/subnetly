using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using static Subnetly.Texts;

namespace Subnetly.Tests;

public class AddressPropertiesTests
{
    [Fact]
    public void SpreadsheetTextKeepsFieldOrderAndEscapesEmbeddedSeparators()
    {
        var entry = new Entry(Network.Parse("10.0.0.7"), State.Assigned, "=1+2", "00:11:22:33:44:55",
            "line 1\n\"two\"\t3", "GE7", Entry.Pack(new() { ["Bay"] = "B07", ["Zone"] = "West" }));
        var text = AddressProperties.ClipboardText(entry, T("Assigned"),
            [new("Zone", []), new("Note", []), new("Bay", [])]);
        Assert.StartsWith($"{T("IP")}\t{T("Mac")}\t{T("Host")}\t{T("Status")}\t{T("Port")}\t{T("Description")}\tZone\tNote\tBay", text);
        Assert.EndsWith($"{Environment.NewLine}10.0.0.7\t00:11:22:33:44:55\t'=1+2\t{T("Assigned")}\tGE7\t\"line 1\n\"\"two\"\"\t3\"\tWest\t\tB07", text);
    }

    [AvaloniaFact]
    public async Task MenusCopySavedRowAndInspectorCopiesCurrentDraftWithoutSaving()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "props.subnetly"), true);
            db.Save(new(0, "A", "Test", new("10.0.0.0/29"), "10.0.0.1"));
            db.Define(new("Bay", []));
            db.Define(new("Zone", ["East", "West"]));
            var subnet = db.Subnets().Single();
            var entry = new Entry(subnet.Net.Start + 3, State.Reserved, "EV-03", Port: "GE3",
                Extra: Entry.Pack(new() { ["Bay"] = "B03", ["Zone"] = "East" }));
            db.Save(subnet, entry);
            var window = new MainWindow(new Workspace(db));
            window.Show();
            try
            {
                var clipboard = window.Clipboard!;
                void Invoke(Control source, string key)
                {
                    var item = source.ContextMenu!.Items.OfType<MenuItem>().Single(m => Equals(m.Header, T(key)));
                    Assert.True(item.IsEnabled);
                    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                }
                IEnumerable<T> Find<T>() => window.GetLogicalDescendants().OfType<T>();
                void Click(string key) => Find<Button>().Single(b => Equals(b.Content, T(key)))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var row = window.GetVisualDescendants().OfType<DataGridRow>()
                    .Single(r => r.DataContext is MainWindow.AddressRow a && a.Item.IP == entry.IP);
                Invoke(row, "CopyProperties");
                var saved = await clipboard.TryGetTextAsync();
                Assert.EndsWith($"10.0.0.3\t\tEV-03\t{T("Reserved")}\tGE3\t\tB03\tEast", saved);
                Click("Grid");
                window.UpdateLayout();
                var grid = Find<Grid>().Single(g => g.ColumnDefinitions.Count == 16);
                Invoke(grid.Children[0], "CopyProperties");
                Assert.Contains(T("Network"), await clipboard.TryGetTextAsync());
                Invoke(grid.Children[1], "CopyProperties");
                Assert.Contains($"{T("Gateway")} ({T("Reserved")})", await clipboard.TryGetTextAsync());
                Invoke(grid.Children[3], "CopyProperties");
                Assert.Equal(saved, await clipboard.TryGetTextAsync());
                Invoke(grid.Children[3], "Edit");
                Find<TextBox>().Single(b => b.Text == "EV-03").Text = "EV-003";
                Find<TextBox>().Single(b => b.Text == "B03").Text = "B003";
                Find<ComboBox>().Single(b => Equals(b.SelectedItem, "East")).SelectedIndex = 2;
                Click("CopyProperties");
                Assert.EndsWith($"10.0.0.3\t\tEV-003\t{T("Reserved")}\tGE3\t\tB003\tWest", await clipboard.TryGetTextAsync());
                Click("Copy");
                Assert.Equal(entry.IP, await clipboard.TryGetTextAsync());
                Assert.Equal(entry, Assert.Single(db.Entries(subnet)));
                Assert.False(db.CanUndo);
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }
}
