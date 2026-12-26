using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using static Subnetly.Texts;

namespace Subnetly;

internal sealed class ThemePalette(string key, string primary, string highlight)
{
    internal static readonly ThemePalette[] All =
    [
        new("ClassicBlue", "#4165DC", "#789AFF"),
        new("Lagoon", "#007C78", "#38CBBE"),
        new("Iris", "#744EC5", "#B49BFF"),
        new("Berry", "#B63769", "#FA80AC"),
        new("Amber", "#A85309", "#FFB052"),
        new("Graphite", "#45494D", "#939597")
    ];

    internal static ThemePalette Find(string? key) => All.FirstOrDefault(p => p.Key == key) ?? All[0];
    internal string Key { get; } = key;
    internal SolidColorBrush Primary { get; } = new(Color.Parse(primary));
    internal Color Highlight { get; } = Color.Parse(highlight);
    internal SolidColorBrush Selection { get; } = new() { Opacity = .26 };
    internal SolidColorBrush Tint { get; } = new() { Opacity = .055 };
    internal SolidColorBrush Outline { get; } = new();

    internal static void StyleNeutral(Button button)
    {
        static ResourceDictionary States(string hover, string pressed) => new()
        {
            ["ButtonBackgroundPointerOver"] = Brush.Parse(hover),
            ["ButtonBackgroundPressed"] = Brush.Parse(pressed)
        };

        // Fluent starts with 20% black on light surfaces and 20% white on dark ones.
        var themes = button.Resources.ThemeDictionaries;
        themes[ThemeVariant.Light] = States("#45000000", "#59000000");
        themes[ThemeVariant.Dark] = States("#24FFFFFF", "#14FFFFFF");
    }

    internal void StylePrimary(Button button)
    {
        var color = Primary.Color;
        SolidColorBrush Shade(double factor) => new(Color.FromRgb(
            (byte)(color.R * factor), (byte)(color.G * factor), (byte)(color.B * factor)));
        button.Background = Primary;
        button.Foreground = Brushes.White;
        button.Resources["ButtonBackgroundPointerOver"] = Shade(.90);
        button.Resources["ButtonBackgroundPressed"] = Shade(.76);
        button.Resources["ButtonForegroundPointerOver"] = Brushes.White;
        button.Resources["ButtonForegroundPressed"] = Brushes.White;
    }
}

public partial class MainWindow
{
    static ThemePalette palette = ThemePalette.All[0];
    static IBrush Tint => palette.Tint;
    static IBrush Selection => palette.Selection;
    static IBrush Outline => palette.Outline;

    void RefreshHighlights()
    {
        var color = ActualThemeVariant == ThemeVariant.Dark ? palette.Highlight : palette.Primary.Color;
        palette.Outline.Color = palette.Tint.Color = palette.Selection.Color = color;
    }

    void ApplyPalette()
    {
        palette = ThemePalette.Find(vm.Options.Palette);
        RefreshHighlights();
        var fluent = Application.Current!.Styles.OfType<FluentTheme>().First();
        void SetAccent(ThemeVariant theme, Color color)
        {
            if (!fluent.Palettes.TryGetValue(theme, out var resources))
                fluent.Palettes[theme] = resources = new ColorPaletteResources();
            resources.Accent = color;
        }
        SetAccent(ThemeVariant.Light, palette.Primary.Color);
        SetAccent(ThemeVariant.Dark, palette.Highlight);
    }

    static UniformGrid PalettePicker(string current, Action<string> select)
    {
        var choices = new UniformGrid { Columns = 2 };
        foreach (var option in ThemePalette.All)
        {
            var swatch = new Border { Width = 18, Height = 18, Background = option.Primary, CornerRadius = new(5) };
            var choice = new RadioButton
            {
                Content = Row(swatch, Label(T(option.Key), 14)),
                VerticalContentAlignment = VerticalAlignment.Center,
                GroupName = "Palette",
                IsChecked = option.Key == current
            };
            Avalonia.Automation.AutomationProperties.SetName(choice, T(option.Key));
            choice.IsCheckedChanged += (_, _) => { if (choice.IsChecked == true) select(option.Key); };
            choices.Children.Add(choice);
        }
        return choices;
    }
}
