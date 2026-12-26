using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.LogicalTree;

[assembly: AvaloniaTestApplication(typeof(Subnetly.Tests.DesktopTests))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]
namespace Subnetly.Tests;

public class DesktopTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [AvaloniaFact]
    public void EditMatrixAndSwitchToTable()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "ui.subnetly"), true);
            db.Save(new Subnet(0, "A", "Test", new("192.168.0.0/24")));
            using var vm = new Workspace(db);
            var window = new MainWindow(vm);
            window.Show();
            Assert.Equal("ui.subnetly", window.Title);
            IEnumerable<T> Controls<T>() => window.GetLogicalDescendants().OfType<T>();
            void Click(string key) => Controls<Button>().Single(b => Equals(b.Content, Texts.T(key)))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var files = Controls<Button>().Single(b => Equals(b.Content, Texts.T("Data")));
            var menu = Assert.IsType<MenuFlyout>(files.Flyout);
            foreach (var key in new[] { "Excel", "Export", "ReadExcel" })
                Assert.Contains(menu.Items.OfType<MenuItem>(), item => item.IsEnabled && Equals(item.Header, Texts.T(key)));
            var toolbox = Assert.IsType<MenuFlyout>(Controls<Button>().Single(b => Equals(b.Content, Texts.T("Tools"))).Flyout);
            Assert.Contains(toolbox.Items.OfType<MenuItem>(), item => Equals(item.Header, Texts.T("Discover")) && item.InputGesture?.Key == Key.D);
            Assert.DoesNotContain(Controls<Button>(), b => Equals(b.Content, Texts.T("Discover")));
            var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            void Press(PhysicalKey key, RawInputModifiers extra = RawInputModifiers.None)
            {
                window.KeyPressQwerty(key, modifier | extra);
                window.KeyReleaseQwerty(key, modifier | extra);
            }
            var grid = Controls<Grid>().Single(g => g.ColumnDefinitions.Count == 16);
            Assert.Equal(256, grid.Children.Count);
            var cell = grid.Children[5];
            var point = cell.TranslatePoint(new Point(10, 10), window)!.Value;
            window.MouseDown(point, Avalonia.Input.MouseButton.Left);
            window.MouseUp(point, Avalonia.Input.MouseButton.Left);
            Controls<TextBox>().First(b => b.IsVisible && b.Watermark == null && b.Text == "").Text = "printer";
            Press(PhysicalKey.S);
            Assert.Equal("printer", Assert.Single(db.Entries(vm.Current!)).Host);
            Press(PhysicalKey.Z);
            Assert.Empty(db.Entries(vm.Current!));
            Press(PhysicalKey.Z, RawInputModifiers.Shift);
            Assert.Equal("printer", Assert.Single(db.Entries(vm.Current!)).Host);
            Press(PhysicalKey.Digit2);
            Assert.True(vm.Table);
            Assert.Contains(Controls<TextBlock>(), t => t.Text == "192.168.0.5");
            window.UpdateLayout();
            ScrollViewer TableScroll() => Controls<ScrollViewer>().First(c => c.Extent.Height > 3000);
            TableScroll().Offset = new Vector(0, 1600);
            window.UpdateLayout();
            var visible = Controls<TextBlock>().First(t => t.Text?.StartsWith("192.168.0.") == true && t.Text.Split('.').Last().All(char.IsDigit) && t.TranslatePoint(default, window)?.Y is > 300 and < 550);
            var target = visible.TranslatePoint(new Point(3, 3), window)!.Value;
            window.MouseDown(target, Avalonia.Input.MouseButton.Left);
            window.MouseUp(target, Avalonia.Input.MouseButton.Left);
            Click("Save");
            window.UpdateLayout();
            Assert.Equal(1600, TableScroll().Offset.Y, 1);
            Press(PhysicalKey.W);
            Assert.False(vm.IsOpen);
            Assert.Equal("Subnetly", window.Title);
            window.Close();
        }
        finally { dir.Delete(true); }
    }
}
