using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    internal async Task<(ExcelOptions Options, string Key)?> ChooseExcelLayout()
    {
        static TextBlock Hint(string key) => new() { Text = T(key), TextWrapping = TextWrapping.Wrap, Opacity = .8 };
        static ComboBox ListOf(string[] items) => new()
        {
            ItemsSource = items,
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var custom = vm.Data.Parameters().Select(f => "@" + f.Name).ToArray();
        string[] columns = [.. AddressExport.ReportKeys, .. custom];
        var mode = ListOf([T("OneSheet"), T("MergeSheets"), T("FullWorkbook")]);
        var title = new TextBox { Watermark = T("SummarySheet"), MaxLength = 31 };
        var single = Stack(Label(T("ReportName")), title);
        var byValue = ListOf(columns.Select(AddressExport.Caption).ToArray());
        byValue.SelectedIndex = Array.IndexOf(columns, "Name");
        var normalize = new CheckBox { Content = T("IgnoreSuffix") };
        var grouped = Stack(Label(T("SheetTitle")), byValue, normalize, Hint("MergeHint"));
        string[] sources = [.. AddressExport.TitleKeys, .. custom];
        var original = ListOf(sources.Select(AddressExport.Caption).ToArray());
        var full = Stack(Label(T("SheetTitle")), original, Hint("FullHint"));

        var checks = new WrapPanel();
        var boxes = columns.Select(k => new CheckBox
        {
            Content = Label(AddressExport.Caption(k)),
            IsChecked = true,
            IsEnabled = k != "IP",
            Width = 172
        }).ToArray();
        foreach (var box in boxes)
        {
            ToolTip.SetTip(box, ((TextBlock)box.Content!).Text);
            checks.Children.Add(box);
        }
        void Select(bool all)
        {
            foreach (var box in boxes) box.IsChecked = all || !box.IsEnabled;
        }
        var report = Stack(Row(Label(T("ReportColumns"), 14, true), Btn("AllColumns", () => Select(true)),
            Btn("OnlyIp", () => Select(false))), new ScrollViewer { Content = checks, MaxHeight = 178 }, Hint("ReportHint"));
        var body = Stack(Label(T("ExcelMode"), 15, true), mode, single, grouped, full, report);
        var prompt = Dialog("Excel", body, 600);
        void Refresh()
        {
            single.IsVisible = mode.SelectedIndex == (int)ExcelLayout.Single;
            grouped.IsVisible = mode.SelectedIndex == (int)ExcelLayout.ByValue;
            full.IsVisible = mode.SelectedIndex == (int)ExcelLayout.Workspace;
            report.IsVisible = !full.IsVisible;
        }
        mode.SelectionChanged += (_, _) => Refresh();
        Refresh();
        body.Children.Add(Row(Btn("Cancel", () => prompt.Close(false)), Btn("Save", () => prompt.Close(true), true)));
        if (!await prompt.ShowDialog<bool>(this)) return null;
        var selected = columns.Where((_, i) => boxes[i].IsChecked == true).ToArray();
        var options = new ExcelOptions((ExcelLayout)mode.SelectedIndex, selected, title.Text ?? "", normalize.IsChecked == true);
        return (options, full.IsVisible ? sources[original.SelectedIndex] : columns[byValue.SelectedIndex]);
    }
}
