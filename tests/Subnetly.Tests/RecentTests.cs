using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using System.Text.Json;
using static Subnetly.Texts;

namespace Subnetly.Tests;

public class RecentTests
{
    [Fact]
    public void HistoryIsBoundedUniqueAndSurvivesSettingsRoundTrip()
    {
        var prefs = JsonSerializer.Deserialize<Preferences>("{}")!;
        for (int i = 0; i < 14; i++) prefs = prefs.Remember($"{i}.subnetly");
        prefs = prefs.Remember("8.subnetly");
        var restored = JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(prefs))!;
        Assert.Equal(10, restored.RecentFiles!.Length);
        Assert.Equal("8.subnetly", restored.RecentFiles[0]);
        Assert.Equal("13.subnetly", restored.RecentFiles[1]);
        Assert.Equal(10, restored.RecentFiles.Distinct().Count());
        Assert.DoesNotContain("3.subnetly", restored.RecentFiles);
    }

    [AvaloniaFact]
    public async Task RecentSubmenuDistinguishesSameNamesAndOnlyRemovesMissingPathAfterConfirmation()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var first = Path.Combine(temp.FullName, "demo_test.subnetly");
            var second = Path.Combine(temp.CreateSubdirectory("two").FullName, "demo_test.subnetly");
            using var vm = new Workspace(new Store(first, true));
            vm.Open(new Store(second, true));
            vm.CloseFile();
            var window = new MainWindow(vm);
            window.Show();
            try
            {
                MenuItem Recent()
                {
                    var file = window.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, T("Data")));
                    return ((MenuFlyout)file.Flyout!).Items.OfType<MenuItem>().Single(i => Equals(i.Header, T("Recent")));
                }
                var items = Recent().Items.OfType<MenuItem>().ToArray();
                Assert.Equal(2, items.Length);
                Assert.NotEqual(((TextBlock)items[0].Header!).Text, ((TextBlock)items[1].Header!).Text);
                items[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal(first, vm.Data.Path);
                Assert.Equal([first, second], vm.Options.RecentFiles!);
                Directory.Delete(Path.GetDirectoryName(second)!, true);
                foreach (var key in new[] { "RecentKeep", "RecentRemove" })
                {
                    var pending = window.OpenRecent(second);
                    var prompt = window.OwnedWindows.Single();
                    Assert.Equal(T("RecentMissing"), prompt.Title);
                    Assert.Equal(2, Recent().Items.Count);
                    prompt.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, T(key)))
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await pending;
                    Assert.Equal(first, vm.Data.Path);
                }
                Assert.Single(Recent().Items);
                Assert.Equal([first], vm.Options.RecentFiles!);
                Assert.False(File.Exists(second));
            }
            finally { window.Close(); }
        }
        finally { temp.Delete(true); }
    }
}
