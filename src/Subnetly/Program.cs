using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.Layout;
using Avalonia.Styling;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Themes.Fluent;

namespace Subnetly;

public class App : Application
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--apply-update", var pid] && int.TryParse(pid, out var parent))
        {
            UpdateInstaller.Apply(parent);
            return;
        }
        UpdateInstaller.CleanupStage();
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }

    public override void Initialize()
    {
        Name = "Subnetly";
        Styles.Add(new FluentTheme());
        Resources.ThemeDictionaries[ThemeVariant.Light] = new ResourceDictionary
        {
            ["TextSelectionBackground"] = Brush.Parse("#C8C8C8"),
            ["TextSelectionForeground"] = Brush.Parse("#383838"),
            ["LabelSelectionBackground"] = Brush.Parse("#C8C8C8")
        };
        Resources.ThemeDictionaries[ThemeVariant.Dark] = new ResourceDictionary
        {
            ["TextControlBackgroundFocused"] = Brush.Parse("#383838"),
            ["TextSelectionBackground"] = Brushes.Black,
            ["TextSelectionForeground"] = Brush.Parse("#DEDEDE"),
            ["LabelSelectionBackground"] = Brush.Parse("#505050")
        };
        Styles.Add(new Style(x => x.OfType<TextBox>())
        {
            Setters =
            {
                new Setter(TextBox.SelectionBrushProperty, new DynamicResourceExtension("TextSelectionBackground")),
                new Setter(TextBox.SelectionForegroundBrushProperty, new DynamicResourceExtension("TextSelectionForeground")),
                new Setter(TextBox.MinHeightProperty, 34d),
                new Setter(TextBox.MaxHeightProperty, 180d),
                new Setter(TextBox.TextWrappingProperty, TextWrapping.Wrap),
                new Setter(TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center)
            }
        });
        Styles.Add(new Style(x => x.OfType<SelectableTextBlock>())
        {
            Setters =
            {
                new Setter(SelectableTextBlock.SelectionBrushProperty, new DynamicResourceExtension("LabelSelectionBackground")),
                new Setter(SelectableTextBlock.SelectionForegroundBrushProperty, new DynamicResourceExtension("TextSelectionForeground"))
            }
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

    internal static string? DocumentPath(IEnumerable<string>? args)
    {
        var path = args?.FirstOrDefault(arg => arg.EndsWith(".subnetly", StringComparison.OrdinalIgnoreCase));
        return path == null ? null : Path.GetFullPath(path);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var workspace = new Workspace();
            var window = new MainWindow(workspace);
            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, e) =>
            {
                if (window.DeferExit(() => desktop.TryShutdown())) e.Cancel = true;
            };
            var pending = DocumentPath(desktop.Args);
            bool started = false;
            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime lifetime)
            {
                lifetime.Activated += async (_, e) =>
                {
                    if (e is not FileActivatedEventArgs files) return;
                    var path = DocumentPath(files.Files.Select(f => f.TryGetLocalPath()).OfType<string>());
                    if (path == null) return;
                    if (!started) { pending = path; return; }
                    window.Activate();
                    if (!window.IsEnabled || workspace.IsOpen && workspace.Data.Path == path) return;
                    await window.OpenDatabase(path);
                };
            }
            window.Opened += (_, _) =>
            {
                if (OperatingSystem.IsMacOS()) MacDockIcon.Apply();
                // Allow Finder's startup activation to take priority over the last workspace.
                Dispatcher.UIThread.Post(async () =>
                {
                    started = true;
                    await window.StartAsync(pending);
                    if (desktop.Args is ["--update-failed"]) window.ReportFailedUpdate();
                    else await window.CheckUpdates(true);
                }, DispatcherPriority.Background);
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
