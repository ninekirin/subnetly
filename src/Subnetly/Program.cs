using Avalonia.Layout;
using Avalonia.Styling;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace Subnetly;

public class App : Application
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);

    public override void Initialize()
    {
        Name = "Subnetly";
        Styles.Add(new FluentTheme());
        Styles.Add(new Style(x => x.OfType<TextBox>())
        {
            Setters = { new Setter(TextBox.MinHeightProperty, 34d),
                new Setter(TextBox.MaxHeightProperty, 180d),
                new Setter(TextBox.TextWrappingProperty, Avalonia.Media.TextWrapping.Wrap), new Setter(TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center) }
        });
        Styles.Add(new Style(x => x.OfType<ComboBox>())
        {
            Setters = { new Setter(ComboBox.HeightProperty, 34d), new Setter(ComboBox.VerticalContentAlignmentProperty, VerticalAlignment.Center) }
        });
        Styles.Add(new Style(x => x.OfType<CheckBox>())
        {
            Setters = { new Setter(CheckBox.MinHeightProperty, 34d) }
        });
        Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://Subnetly/")) { Source = new Uri("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml") });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
            desktop.MainWindow.Opened += (_, _) =>
            {
                if (OperatingSystem.IsMacOS())
                    MacDockIcon.Apply();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
