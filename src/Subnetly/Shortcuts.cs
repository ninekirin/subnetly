using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    static readonly Dictionary<string, KeyGesture> Shortcuts = new()
    {
        ["PasteTable"] = new(Key.V, Mod),
        ["CopyCells"] = new(Key.C, Mod),
        ["CopyHeaders"] = new(Key.C, Mod | KeyModifiers.Shift),
        ["EditCell"] = new(Key.F2),
        ["New"] = new(Key.N, Mod | KeyModifiers.Shift),
        ["CloseFile"] = new(Key.W, Mod),
        ["Open"] = new(Key.O, Mod),
        ["Add"] = new(Key.N, Mod),
        ["SaveAs"] = new(Key.S, Mod | KeyModifiers.Shift),
        ["Save"] = new(Key.S, Mod),
        ["GlobalFind"] = new(Key.F, Mod | KeyModifiers.Shift),
        ["Search"] = new(Key.F, Mod),
        ["Undo"] = new(Key.Z, Mod),
        ["Redo"] = new(Key.Z, Mod | KeyModifiers.Shift),
        ["ReadExcel"] = new(Key.I, Mod),
        ["Excel"] = new(Key.E, Mod),
        ["Import"] = new(Key.I, Mod | KeyModifiers.Shift),
        ["Export"] = new(Key.E, Mod | KeyModifiers.Shift),
        ["Grid"] = new(Key.D1, Mod),
        ["Table"] = new(Key.D2, Mod),
        ["Calc"] = new(Key.K, Mod),
        ["Discover"] = new(Key.D, Mod | KeyModifiers.Shift),
        ["Settings"] = new(Key.OemComma, Mod)
    };
    static readonly string[] FileKeys = ["New", "Open", "Recent", "Save", "SaveAs", "AutoSave", "CloseFile", "-", "Reveal", "DefaultApp", "-", "ReadExcel", "Excel", "-", "Import", "Export"];
    static readonly string[] EditKeys = ["Undo", "Redo", "-", "Add", "PasteTable", "-", "Search", "GlobalFind", "-", "Grid", "Table", "ResetWidths"];
    static readonly string[] ToolKeys = ["Calc", "LookupVendor", "Discover", "NatTester", "-", "Fields", "Settings", "-", "CheckUpdates", "About"];
    Func<bool>? saveEditor;

    static string Hint(string key)
    {
        if (!Shortcuts.TryGetValue(key, out var gesture)) return T(key);
        bool mac = OperatingSystem.IsMacOS();
        string mod = mac ? "⌘" : "Ctrl+";
        string shift = gesture.KeyModifiers.HasFlag(KeyModifiers.Shift) ? mac ? "⇧" : "Shift+" : "";
        string letter = gesture.Key switch { Key.OemComma => ",", Key.D1 => "1", Key.D2 => "2", _ => gesture.Key.ToString() };
        return $"{T(key)}   {(mac ? shift + mod : mod + shift)}{letter}";
    }

    static void CloseOnEscape(Window window)
    {
        window.KeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
    }

    void AttachTableKeys(DataGrid table, Action<DataGridColumn, AddressRow> editCell, TableSelection selection, Action<bool> copy, Action clear)
    {
        table.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Source is TextBox or ComboBox { IsDropDownOpen: false } && e.Key == Key.Enter)
            {
                e.Handled = true;
                table.CommitEdit();
                return;
            }
            if (e.Source is Visual v && v.GetSelfAndVisualAncestors().Any(a => a is TextBox or ComboBox)) return;
            if (e.Key == Key.Back && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                clear();
                return;
            }
            if (e.Key == Key.A && e.KeyModifiers == Mod)
            {
                e.Handled = true;
                selection.SelectAll();
                return;
            }
            if (Shortcuts["PasteTable"].Matches(e))
            {
                e.Handled = true;
                _ = PasteTable(true);
                return;
            }
            if (Shortcuts["CopyCells"].Matches(e) || Shortcuts["CopyHeaders"].Matches(e))
            {
                e.Handled = true;
                copy(Shortcuts["CopyHeaders"].Matches(e));
                return;
            }
            if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageDown or Key.PageUp or Key.Tab)
                selection.Navigate(e);
            if (table.SelectedItem is not AddressRow row ||
                table.CurrentColumn == null || table.SelectedItems.Count != 1) return;
            if (Shortcuts["EditCell"].Matches(e) || e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                editCell(table.CurrentColumn, row);
            }
        }, RoutingStrategies.Tunnel);
        table.AddHandler(TextInputEvent, (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl) ||
                e.Source is Visual v && v.GetSelfAndVisualAncestors().Any(a => a is TextBox or ComboBox) ||
                table.SelectedItems.Count != 1 || table.SelectedItem is not AddressRow row ||
                table.CurrentColumn is not { IsReadOnly: false } column) return;
            editCell(column, row);
            if (column.GetCellContent(row) is TextBox editor)
            {
                editor.Text = e.Text;
                editor.CaretIndex = e.Text.Length;
            }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    void HandleKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || !IsEnabled) return;
        if (e.Key == Key.Escape && inspector.Content != null)
        {
            inspector.Content = null;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F2) return;
        var key = Shortcuts.FirstOrDefault(p => p.Value.Matches(e)).Key;
        if (key == null && !OperatingSystem.IsMacOS() && e.KeyModifiers == Mod && e.Key == Key.Y) key = "Redo";
        if (key == null || key is "CopyCells" or "CopyHeaders" || !Enabled(key)) return;
        e.Handled = true;
        InvokeCommand(key);
    }

    bool Enabled(string key) => key switch
    {
        "PasteTable" => vm.Table && vm.Current != null,
        "Recent" => vm.Options.RecentFiles is { Length: > 0 },
        "ResetWidths" => vm.IsOpen && vm.Data.View.Widths.Count > 0,
        "GlobalFind" or "Save" or "SaveAs" or "CloseFile" or "Fields" or "Discover" or "Add" => vm.IsOpen,
        "Reveal" => vm.IsOpen && !vm.IsUntitled,
        "Import" or "Export" or "Excel" or "Grid" or "Table" or "Search" => vm.Current != null,
        "Undo" => vm.IsOpen && vm.Data.CanUndo || FocusManager?.GetFocusedElement() is TextBox { CanUndo: true },
        "Redo" => vm.IsOpen && vm.Data.CanRedo || FocusManager?.GetFocusedElement() is TextBox { CanRedo: true },
        _ => true
    };

    void InvokeCommand(string key)
    {
        if (!IsEnabled || !Enabled(key)) return;
        switch (key)
        {
            case "Undo":
            case "Redo":
                if (FocusManager?.GetFocusedElement() is TextBox input)
                {
                    if (key == "Undo") input.Undo(); else input.Redo();
                }
                else Step(key == "Redo");
                break;
            case "PasteTable":
                if (FocusManager?.GetFocusedElement() is TextBox inputBox) inputBox.Paste();
                else _ = PasteTable(true);
                break;
            case "DefaultApp": DefaultApp(); break;
            case "AutoSave": _ = ToggleAutoSave(); break;
            case "Add": SubnetForm(null); break;
            case "Save": _ = SaveFile(); break;
            case "SaveAs": _ = SaveFile(true); break;
            case "ResetWidths":
                vm.Data.View.Widths.Clear();
                fitCurrentColumns?.Invoke();
                SaveViewPreferences();
                RefreshNativeCommands();
                break;
            case "GlobalFind": GlobalFind(); break;
            case "Search": search?.Focus(); search?.SelectAll(); break;
            case "Grid": case "Table": vm.Table = key == "Table"; ShowAddresses(); break;
            case "Discover": Discover(); break;
            case "NatTester": ShowNatTester(); break;
            case "Fields": Fields(); break;
            case "LookupVendor": VendorLookup(); break;
            case "Calc": Calculator(); break;
            case "Settings": Settings(); break;
            case "CheckUpdates": _ = CheckUpdates(false); break;
            case "About": About(); break;
            default: FileAction(key); break;
        }
    }

    static string MenuTitle(string key) => T(key switch
    {
        "Search" => "SearchCommand",
        "Reveal" when OperatingSystem.IsMacOS() => "Finder",
        _ => key
    });

    Button MenuButton(string name, string[] keys)
    {
        var button = Btn(name, () => { });
        var menu = new MenuFlyout();
        foreach (var key in keys)
        {
            if (key == "-") { menu.Items.Add(new Separator()); continue; }
            var item = new MenuItem { Header = MenuTitle(key), InputGesture = Shortcuts.GetValueOrDefault(key), IsEnabled = Enabled(key) };
            if (key == "AutoSave")
            {
                autoSaveItem = item;
                item.ToggleType = MenuItemToggleType.CheckBox;
                item.IsChecked = vm.Options.AutoSave;
            }
            if (key == "Recent") recentMenu = item;
            else item.Click += (_, _) => InvokeCommand(key);
            menu.Opening += (_, _) => item.IsEnabled = Enabled(key);
            menu.Items.Add(item);
        }
        button.Flyout = menu;
        return button;
    }

    Button HistoryButton(bool redo)
    {
        var key = redo ? "Redo" : "Undo";
        var button = Btn(key, () => Step(redo));
        button.Width = button.Height = 34;
        button.Padding = new Thickness(6);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.Content = new PathIcon
        {
            Width = 17,
            Height = 16,
            Data = Geometry.Parse("M 8.7,2.3 A 1,1 0 0 1 10.1,3.7 L 5.8,8 H 13 A 8,8 0 0 1 13,24 H 7 A 1,1 0 0 1 7,22 H 13 A 6,6 0 0 0 13,10 H 5.8 L 10.1,14.3 A 1,1 0 0 1 8.7,15.7 L 2.7,9.7 A 1,1 0 0 1 2.7,8.3 Z"),
            RenderTransform = redo ? new ScaleTransform(-1, 1) : null
        };
        ToolTip.SetTip(button, Hint(key));
        AutomationProperties.SetName(button, T(key));
        return button;
    }
}
