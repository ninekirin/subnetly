using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Subnetly;

public partial class MainWindow
{
    // Only distribute surplus space. A narrow viewport should scroll, never compress the text.
    internal static double[] FitWidths(string[] keys, Dictionary<string, double> manual, double viewport, double[] content)
    {
        double[] weights = [1, 1, 2, 1, 1.5, 3.5];
        var sizes = new double[keys.Length];
        var stretch = new double[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            if (manual.TryGetValue(keys[i], out var width))
                sizes[i] = Math.Clamp(width, 65, 10000);
            else
            {
                sizes[i] = content[i];
                stretch[i] = i < weights.Length ? weights[i] : 2;
            }
        }
        var remaining = Math.Floor(viewport - sizes.Sum());
        var total = stretch.Sum();
        if (remaining <= 0 || total <= 0) return sizes;
        double cumulative = 0, spent = 0;
        for (int i = 0; i < sizes.Length; i++)
        {
            cumulative += stretch[i];
            var next = Math.Round(remaining * cumulative / total);
            sizes[i] += next - spent;
            spent = next;
        }
        return sizes;
    }

    static double ContentWidth(DataGrid table, DataGridColumn column, IEnumerable<string> values, TextBlock? sample = null)
    {
        var text = new TextBlock
        {
            FontSize = sample?.FontSize ?? Math.Max(15, table.FontSize),
            FontFamily = sample?.FontFamily ?? table.FontFamily,
            FontWeight = sample?.FontWeight ?? table.FontWeight
        };
        double Measure(string value)
        {
            text.Text = value;
            text.Measure(Size.Infinity);
            return text.DesiredSize.Width;
        }
        var padding = Math.Max(42, (sample?.Margin.Left ?? 0) + (sample?.Margin.Right ?? 0) + 16);
        var title = (column.Header as TextBlock)?.Text ?? column.Header?.ToString() ?? "";
        var required = Measure(title) + 40;
        foreach (var value in values.Distinct(StringComparer.Ordinal))
            if (value.Length > 0) required = Math.Max(required, Measure(value) + padding);
        return Math.Max(column.MinWidth, Math.Ceiling(required));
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
                var values = table.ItemsSource.Cast<object>().Select(row => value(row, col));
                col.Width = new DataGridLength(Math.Min(10000, ContentWidth(table, col, values, sample)));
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
                moving.Width = new DataGridLength(Math.Clamp(width + e.GetPosition(null).X - origin, moving.MinWidth, 10000));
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
