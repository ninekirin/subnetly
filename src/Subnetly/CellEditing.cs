using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Utils;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    sealed class AddressColumn(int index, Parameter? field) : DataGridColumn
    {
        public int Index => index;

        protected override Control GenerateElement(DataGridCell cell, object dataItem)
        {
            cell.Bind(BackgroundProperty, new Binding($"Highlights[{index}]") { Mode = BindingMode.OneWay });
            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0) };
            text.Bind(TextBlock.TextProperty, new Binding($"Cells[{index}]"));
            if (index == 1) text.Bind(ToolTip.TipProperty, new Binding(nameof(AddressRow.VendorHint)));
            return index == 0 ? WithIndicator(text) : text;
        }

        protected override Control GenerateEditingElement(DataGridCell cell, object dataItem, out ICellEditBinding binding)
        {
            binding = null!;
            if (index == 3 || field?.Options.Length > 0)
                return new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new(6, 2) };
            return new TextBox { Padding = new(6, 2), TextWrapping = TextWrapping.NoWrap, VerticalContentAlignment = VerticalAlignment.Center };
        }

        protected override object PrepareCellForEdit(Control editor, RoutedEventArgs args)
        {
            var row = (AddressRow)editor.DataContext!;
            string value = index == 3 ? T(row.Item.Status.ToString()) : row.Cells[index];
            if (editor is ComboBox combo)
            {
                combo.ItemsSource = index == 3 ? States.Select(T).ToArray() :
                    field!.Options.Prepend("").Append(value).Distinct().ToArray();
                combo.SelectedItem = value;
            }
            else
            {
                var box = (TextBox)editor;
                box.Text = value;
                box.SelectAll();
            }
            return value;
        }
    }

    static DataGridColumn? HitColumn(DataGrid table, Visual? source)
    {
        var cell = source?.GetSelfAndVisualAncestors().OfType<DataGridCell>().FirstOrDefault();
        if (cell?.FindAncestorOfType<DataGridRow>() is not { } row || cell.Content == null) return null;
        return table.Columns.FirstOrDefault(c => ReferenceEquals(c.GetCellContent(row), cell.Content));
    }

    Action<DataGridColumn, AddressRow> EnableCellEditing(DataGrid table, Subnet subnet, List<Parameter> fields, TextBlock error, TableSelection selection)
    {
        bool requested = false;
        Entry? pending = null;
        void EditCell(DataGridColumn column, AddressRow row)
        {
            if (column.IsReadOnly || !subnet.Net.Contains(row.Item.Address)) return;
            table.SelectedItem = row;
            table.CurrentColumn = column;
            table.Focus();
            requested = true;
            try { table.BeginEdit(); }
            finally { requested = false; }
        }
        table.BeginningEdit += (_, e) =>
        {
            // Keep double-click for the inspector. Only explicit cell edits enter the grid editor.
            e.Cancel = !requested;
            if (!e.Cancel) error.IsVisible = false;
        };
        Action? stopWatching = null;
        table.PreparingCellForEdit += (_, e) =>
        {
            var row = (AddressRow)e.Row.DataContext!;
            int index = ((AddressColumn)e.Column).Index;
            var initial = index == 3 ? T(row.Item.Status.ToString()) : row.Cells[index];
            void Changed(object? sender, EventArgs args)
            {
                var value = sender is ComboBox choice ? choice.SelectedItem?.ToString() : ((TextBox)sender!).Text;
                selection.CellChanged = value != initial;
                UpdateTitle();
            }
            if (e.EditingElement is TextBox box)
            {
                box.TextChanging += Changed;
                stopWatching = () => box.TextChanging -= Changed;
            }
            if (e.EditingElement is ComboBox choice)
            {
                choice.SelectionChanged += Changed;
                stopWatching = () => choice.SelectionChanged -= Changed;
            }
        };
        table.CellEditEnding += (_, e) =>
        {
            pending = null;
            error.IsVisible = false;
            if (e.EditAction != DataGridEditAction.Commit || e.Row.DataContext is not AddressRow row) return;
            var column = ((AddressColumn)e.Column).Index;
            var value = e.EditingElement is ComboBox combo ? combo.SelectedItem?.ToString() ?? "" : Value((TextBox)e.EditingElement);
            try
            {
                var entry = AddressProperties.Edit(row.Item, column, value, fields);
                if (entry != row.Item) pending = entry;
            }
            catch (FormatException ex)
            {
                error.Text = ex.Message;
                error.IsVisible = true;
                e.Cancel = true;
            }
        };
        table.CellEditEnded += (_, e) =>
        {
            stopWatching?.Invoke();
            stopWatching = null;
            selection.CellChanged = false;
            UpdateTitle();
            if (e.EditAction == DataGridEditAction.Commit && pending is { } item)
            {
                pending = null;
                SaveAddress(subnet, item);
            }
        };
        return EditCell;
    }
}
