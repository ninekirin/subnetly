using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Subnetly;

public partial class MainWindow
{
    // Allocate readable minima first. A narrower window never changes the stored preferences.
    internal static double[] FitWidths(string[] keys, Dictionary<string, double> manual, double viewport)
    {
        const double minimum = 65;
        double[] preferred = [136, 168, 104, 90, 104, 130];
        double[] weights = [1, 1, 2, 1, 1.5, 3.5];
        var sizes = Enumerable.Repeat(minimum, keys.Length).ToArray();
        var remaining = Math.Floor(viewport) - sizes.Sum();
        if (remaining <= 0) return sizes;

        void Allocate(Func<int, double> request)
        {
            var wants = Enumerable.Range(0, keys.Length).Select(request).ToArray();
            var total = wants.Sum();
            if (total <= 0 || remaining <= 0) return;
            var budget = Math.Min(total, remaining);
            double cumulative = 0, spent = 0;
            for (int i = 0; i < sizes.Length; i++)
            {
                cumulative += wants[i];
                var next = Math.Round(budget * cumulative / total);
                sizes[i] += next - spent;
                spent = next;
            }
            remaining -= spent;
        }

        Allocate(i =>
        {
            var ideal = i < preferred.Length ? preferred[i] : 100;
            return Math.Max(0, Math.Min(manual.GetValueOrDefault(keys[i], ideal), ideal) - minimum);
        });
        Allocate(i => Math.Max(0, Math.Clamp(manual.GetValueOrDefault(keys[i]), minimum, 10000) - sizes[i]));
        Allocate(i => manual.ContainsKey(keys[i]) ? 0 : remaining * (i < weights.Length ? weights[i] : 2));
        return sizes;
    }

    static void EnableSizing(DataGrid table, Func<object, DataGridColumn, string> value, Action<DataGridColumn>? resized = null)
    {
        DataGridColumn? Divider(PointerEventArgs e)
        {
            var header = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<DataGridColumnHeader>().FirstOrDefault();
            if (header == null) return null;
            var col = table.Columns.FirstOrDefault(c => ReferenceEquals(c.Header, header.Content));
            var x = e.GetPosition(header).X;
            // Use the native filler only as a hit area, never as a selectable column.
            if (col == null)
                return x <= 9 ? table.Columns.MaxBy(c => c.DisplayIndex) : null;
            if (x <= 9) col = table.Columns.FirstOrDefault(c => c.DisplayIndex == col.DisplayIndex - 1);
            else if (header.Bounds.Width - x > (col.DisplayIndex == table.Columns.Count - 1 ? 15 : 10)) return null;
            return col?.CanUserResize == true ? col : null;
        }

        var resize = new Cursor(StandardCursorType.SizeWestEast);
        DataGridColumn? moving = null;
        double origin = 0, width = 0;
        table.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(table).Properties.IsLeftButtonPressed || Divider(e) is not { } col) return;
            e.Handled = true;
            if (e.ClickCount == 2)
            {
                // The DataGrid cell theme can override the grid's font and inset the text.
                var sample = table.GetVisualDescendants().OfType<DataGridRow>()
                    .Select(row => col.GetCellContent(row) as TextBlock).FirstOrDefault(t => t != null);
                var text = new TextBlock
                {
                    FontSize = sample?.FontSize ?? table.FontSize,
                    FontFamily = sample?.FontFamily ?? table.FontFamily,
                    FontWeight = sample?.FontWeight ?? table.FontWeight
                };
                var padding = Math.Max(42, (sample?.Margin.Left ?? 0) + (sample?.Margin.Right ?? 0) + 16);
                double Measure(string content)
                {
                    text.Text = content;
                    text.Measure(Size.Infinity);
                    return text.DesiredSize.Width;
                }
                var title = (col.Header as TextBlock)?.Text ?? col.Header?.ToString() ?? "";
                var required = Measure(title) + 40;
                foreach (var row in table.ItemsSource.Cast<object>())
                    required = Math.Max(required, Measure(value(row, col)) + padding);
                col.Width = new DataGridLength(Math.Clamp(Math.Ceiling(required), col.MinWidth, 900));
                resized?.Invoke(col);
                return;
            }
            moving = col;
            origin = e.GetPosition(null).X;
            width = col.ActualWidth;
            e.Pointer.Capture(table);
        }, RoutingStrategies.Tunnel);
        table.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (moving != null && e.Pointer.Captured == table)
            {
                moving.Width = new DataGridLength(Math.Max(moving.MinWidth, width + e.GetPosition(null).X - origin));
                e.Handled = true;
            }
            table.Cursor = moving != null || Divider(e) != null ? resize : null;
        }, RoutingStrategies.Tunnel);
        table.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (moving == null || e.Pointer.Captured != table) return;
            e.Handled = true;
            e.Pointer.Capture(null);
        }, RoutingStrategies.Tunnel);
        table.PointerCaptureLost += (_, _) =>
        {
            var column = moving;
            moving = null;
            table.Cursor = null;
            if (column != null && Math.Abs(column.Width.Value - width) > .01) resized?.Invoke(column);
        };
    }
}
