using Avalonia.Controls;
using Avalonia.Media;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    MenuItem? recentMenu;
    NativeMenu? nativeRecent;

    void RefreshRecentMenus()
    {
        if (recentMenu == null) return;
        recentMenu.Items.Clear();
        nativeRecent?.Items.Clear();
        var paths = vm.Options.RecentFiles ?? [];
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            if (paths.Count(p => Preferences.PathComparer.Equals(Path.GetFileName(p), name)) > 1)
                name += $"    {Path.GetDirectoryName(path)}";
            var item = new MenuItem
            {
                Header = new TextBlock
                {
                    Text = name,
                    MaxWidth = 540,
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            };
            ToolTip.SetTip(item, path);
            item.Click += async (_, _) => await OpenRecent(path);
            recentMenu.Items.Add(item);
            if (nativeRecent == null) continue;
            var native = new NativeMenuItem(name);
            native.Click += async (_, _) => await OpenRecent(path);
            nativeRecent.Items.Add(native);
        }
        recentMenu.IsEnabled = Enabled("Recent");
        if (nativeItems.TryGetValue("Recent", out var parent)) parent.IsEnabled = recentMenu.IsEnabled;
    }

    internal async Task OpenRecent(string path)
    {
        try
        {
            // A permissions error is not evidence that the file has been removed.
            File.GetAttributes(path);
            if (!vm.IsOpen || vm.IsUntitled || !Preferences.PathComparer.Equals(Path.GetFullPath(vm.Data.Path), path))
                await OpenDatabase(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            var body = Stack(new SelectableTextBlock { Text = path, TextWrapping = TextWrapping.Wrap },
                Label(T("RecentQuestion"), 14));
            var prompt = Dialog("RecentMissing", body, 460);
            body.Children.Add(Row(Btn("RecentKeep", () => prompt.Close(false), true),
                Btn("RecentRemove", () => prompt.Close(true))));
            if (!await prompt.ShowDialog<bool>(this)) return;
            try { vm.Forget(path); RefreshRecentMenus(); }
            catch (Exception error) { Error(this, error); }
        }
        catch (Exception ex) { Error(this, ex); }
    }
}
