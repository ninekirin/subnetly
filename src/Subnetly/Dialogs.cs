using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using System.Globalization;
using static Subnetly.Texts;
using static Subnetly.Network;

namespace Subnetly;

public partial class MainWindow
{
    static Window Dialog(string key, Control body, int width = 410)
    {
        var w = new Window
        {
            Title = T(key),
            Width = width,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 760,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = new Border { Padding = new Thickness(22), Child = body } }
        };
        CloseOnEscape(w);
        return w;
    }

    static async void Error(Window owner, Exception ex)
    {
        var msg = Label(T(ex is FileVersionException ? "NewerFormat" : ex is ExcelLimitException ? "ExcelLimit" : ex is FormatException ? "Invalid" : "Error"));
        msg.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var panel = Stack(msg);
        var d = Dialog("SubnetlyTitle", panel);
        panel.Children.Add(Btn("Close", d.Close));
        await d.ShowDialog(owner);
    }

    void Form(string key, StackPanel body, Action apply, string submit = "Save", Func<bool>? validate = null, Action? refresh = null)
    {
        var d = Dialog(key, body);
        var save = Btn(submit, () =>
        {
            try
            {
                if (validate?.Invoke() == false) return;
                apply();
                d.Close();
                if (refresh != null) refresh();
                else Build();
            }
            catch (Exception ex) { Error(d, ex); }
        }, true);
        save.IsDefault = true;
        if (submit == "Save")
        {
            ToolTip.SetTip(save, Hint("Save"));
            d.KeyDown += (_, e) =>
            {
                if (!Shortcuts["Save"].Matches(e)) return;
                e.Handled = true;
                save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            };
        }
        body.Children.Add(Row(Btn("Cancel", d.Close), save));
        _ = d.ShowDialog(this);
    }

    static TextBox Field(StackPanel panel, string key, string value = "")
    {
        var input = new TextBox { Text = value };
        panel.Children.Add(Label(T(key)));
        panel.Children.Add(input);
        return input;
    }

    static string Value(TextBox b) => b.Text?.Trim() ?? "";

    void SubnetForm(Subnet? s, string? folder = null)
    {
        var body = Stack();
        var groups = vm.Data.Subnets().Select(n => n.Folder).Where(g => g != "").Distinct().Prepend("").ToList();
        var choices = new ComboBox
        {
            ItemsSource = groups.Select(g => g == "" ? T("Ungrouped") : g).Append(T("NewGroup")).ToArray(),
            SelectedIndex = Math.Max(0, groups.IndexOf(folder ?? s?.Folder ?? vm.Current?.Folder ?? "")),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        body.Children.Add(Label(T("Group")));
        body.Children.Add(choices);
        var errors = new Dictionary<string, (TextBox Input, TextBlock Error)>();
        TextBox Input(StackPanel panel, string key, string initial, bool required = false)
        {
            var caption = T(key == "Group" ? "NewGroupName" : key);
            var input = new TextBox { Text = initial };
            var error = new TextBlock
            {
                IsVisible = false,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                FontSize = 13,
                Foreground = Avalonia.Media.Brush.Parse(ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark ? "#FF9696" : "#BA2727")
            };
            panel.Children.Add(Label(required ? string.Format(T("RequiredLabel"), caption) : caption));
            panel.Children.Add(input);
            panel.Children.Add(error);
            errors.Add(key, (input, error));
            return input;
        }

        var newGroup = Stack();
        newGroup.IsVisible = false;
        body.Children.Add(newGroup);
        var group = Input(newGroup, "Group", "", true);
        var name = Field(body, "Name", s?.Name ?? "");
        var cidr = Input(body, "Cidr", s?.Net.ToString() ?? "", true);
        cidr.Watermark = T("CidrSample");
        var gateway = Input(body, "Gateway", s?.Gateway ?? "");
        var vlan = Input(body, "Vlan", s?.Vlan ?? "");
        var notes = Field(body, "Notes", s?.Notes ?? "");
        string Folder() => newGroup.IsVisible ? Value(group) : groups[choices.SelectedIndex];
        bool submitted = false;
        bool Validate(bool focus)
        {
            submitted = true;
            var issues = vm.Data.CheckSubnet(s?.Id ?? 0, newGroup.IsVisible, Folder(), Value(cidr), Value(gateway), Value(vlan));
            TextBox? first = null;
            foreach (var (key, (input, error)) in errors)
            {
                var issue = issues.GetValueOrDefault(key);
                error.Text = issue?.Message;
                error.IsVisible = issue != null;
                if (issue != null) first ??= input;
            }
            if (focus) first?.Focus();
            return first == null;
        }
        void Recheck()
        {
            if (!submitted || choices.SelectedIndex < 0) return;
            try { Validate(false); }
            catch (Microsoft.Data.Sqlite.SqliteException) { /* Retry on save through the form error handler. */ }
        }
        choices.SelectionChanged += (_, _) =>
        {
            newGroup.IsVisible = choices.SelectedIndex == groups.Count;
            Recheck();
        };
        foreach (var pair in errors.Values)
            pair.Input.TextChanging += (_, _) => Recheck();

        Form(s == null ? "Add" : "Edit", body, () =>
        {
            var selected = Folder();
            var item = new Subnet(s?.Id ?? 0, selected, Value(name), new(Value(cidr)), Value(gateway), Value(vlan), Value(notes));
            vm.Data.Change(() => vm.Select(item with { Id = vm.Data.Save(item) }));
            filterText = "";
        }, validate: () => Validate(true));
    }

    void DeleteSubnet(Subnet s) => Form("Delete", Stack(Label(s.Net.ToString(), 18, true), Label(T("Confirm"))),
        () => { vm.Data.Change(() => vm.Data.Delete(s)); vm.Select(vm.Data.Subnets().FirstOrDefault()); }, "Delete");

    void DefaultApp()
    {
        var key = OperatingSystem.IsMacOS() ? "AssociateMac" : OperatingSystem.IsWindows() ? "AssociateWindows" : "AssociateLinux";
        var hint = Label(T(key));
        hint.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var body = Stack(hint);
        var dialog = Dialog("DefaultApp", body, 480);
        var script = Path.Combine(AppContext.BaseDirectory, "register-subnetly.sh");
        if (OperatingSystem.IsLinux() && File.Exists(script))
        {
            var apply = Btn("SetDefault", () => { }, true);
            apply.Click += async (_, _) =>
            {
                apply.IsEnabled = false;
                try
                {
                    var start = new ProcessStartInfo("/bin/sh") { ArgumentList = { script }, UseShellExecute = false };
                    using var process = Process.Start(start)!;
                    await process.WaitForExitAsync();
                    if (process.ExitCode != 0) throw new IOException();
                    hint.Text = T("Associated");
                }
                catch (Exception ex)
                {
                    apply.IsEnabled = true;
                    if (dialog.IsVisible) Error(dialog, ex);
                }
            };
            body.Children.Add(apply);
        }
        body.Children.Add(Btn("Close", dialog.Close));
        _ = dialog.ShowDialog(this);
    }

    void Settings()
    {
        var languages = new ComboBox
        {
            ItemsSource = new[] { T("System") }.Concat(Languages.Select(l => CultureInfo.GetCultureInfo(l).NativeName)).ToArray(),
            SelectedIndex = Array.IndexOf(Languages, vm.Options.Language) + 1
        };
        var theme = new ComboBox { ItemsSource = new[] { T("System"), T("Light"), T("Dark") }, SelectedIndex = vm.Options.Theme };
        languages.HorizontalAlignment = theme.HorizontalAlignment = HorizontalAlignment.Stretch;
        var selected = ThemePalette.Find(vm.Options.Palette).Key;
        var picker = PalettePicker(selected, key => selected = key);
        var auto = new CheckBox { Content = T("AutoCheck"), IsChecked = vm.Options.AutoCheck };
        Form("Settings", Stack(Label(T("Language")), languages, Label(T("Theme")), theme, Label(T("Palette")), picker, auto),
            () => vm.Configure(languages.SelectedIndex <= 0 ? "" : Languages[languages.SelectedIndex - 1], theme.SelectedIndex, auto.IsChecked == true, selected));
    }

    void About()
    {
        var body = Stack(Label($"Subnetly   {typeof(App).Assembly.GetName().Version!.ToString(3)}", 22, true), Label(T("Tag")), Label(T("Brand")));
        if (vm.IsOpen) body.Children.Add(Label($"{T("FileFormat")}  {vm.Data.FileFormat}"));
        var d = Dialog("About", body);
        body.Children.Add(Btn("Close", d.Close));
        _ = d.ShowDialog(this);
    }

    static void ShowVendor(StackPanel panel, TextBox mac)
    {
        var result = new SelectableTextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 13 };
        void Update()
        {
            var vendor = MacVendor.Lookup(Value(mac));
            result.IsVisible = vendor.Length > 0;
            result.Text = $"{T("Vendor")}  {vendor}";
        }
        panel.Children.Add(result);
        mac.TextChanged += (_, _) => Update();
        Update();
    }

    void VendorLookup()
    {
        var body = Stack();
        var mac = Field(body, "Mac");
        ShowVendor(body, mac);
        body.Children.Add(Label(T("VendorSource"), 12));
        var dialog = Dialog("LookupVendor", body);
        dialog.Opened += (_, _) => mac.Focus();
        body.Children.Add(Btn("Close", dialog.Close));
        _ = dialog.ShowDialog(this);
    }

    void Calculator()
    {
        var body = Stack();
        var input = Field(body, "Cidr", vm.Current?.Net.ToString() ?? "");
        var results = Stack();
        body.Children.Add(results);
        void Update()
        {
            results.Children.Clear();
            if (Value(input) == "") return;
            try
            {
                var n = new Network(Value(input));
                var keys = new[] { "Network", "Mask", "Wildcard", "Broadcast", "First", "Last", "Total", "Usable" };
                string[] values = [Ip(n.Start), Ip(n.Mask), Ip(n.Total - 1), Ip(n.End), Ip(n.First), Ip(n.Last), n.Total.ToString(), n.Usable.ToString()];
                for (int i = 0; i < keys.Length; i++)
                    results.Children.Add(Row(new TextBlock { Text = T(keys[i]), Width = 150 }, new SelectableTextBlock { Text = values[i] }));
            }
            catch (FormatException) { results.Children.Add(Label(T("Invalid"))); }
        }
        input.TextChanged += (_, _) => Update();
        Update();
        _ = Dialog("Calc", body).ShowDialog(this);
    }

    async Task<bool> ConfirmUpgrade(string path, FileVersionException error)
    {
        if (error.Version is < 0 or > Store.FormatVersion) throw error;
        var warning = Label(string.Format(T("UpgradeWarning"), error.Version, Store.FormatVersion));
        warning.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var note = Label(T("UpgradeBackup"));
        note.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var body = Stack(Label(Path.GetFileName(path), 16, true), warning, note);
        var dialog = Dialog("Upgrade", body, 460);
        body.Children.Add(Row(Btn("Cancel", () => dialog.Close(false)), Btn("Upgrade", () => dialog.Close(true), true)));
        return await dialog.ShowDialog<bool>(this);
    }

    internal async Task OpenDatabase(string path)
    {
        try
        {
            Store store;
            try { store = new Store(path); }
            catch (FileVersionException error)
            {
                if (!await ConfirmUpgrade(path, error)) return;
                store = Store.Upgrade(path);
            }
            vm.Open(store);
            Build();
        }
        catch (Exception ex) { Error(this, ex); }
    }

    async void FileAction(string key)
    {
        try
        {
            if (key == "Reveal")
            {
                var pathToFile = Path.GetFullPath(vm.Data.Path);
                var launch = OperatingSystem.IsMacOS()
                    ? new ProcessStartInfo("/usr/bin/open") { ArgumentList = { "-R", pathToFile } }
                    : OperatingSystem.IsWindows()
                        ? new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{pathToFile}\"" }
                        : new ProcessStartInfo("xdg-open") { ArgumentList = { Path.GetDirectoryName(pathToFile)! } };
                using var process = Process.Start(launch);
                return;
            }
            if (key == "ReadExcel") { await ImportExcel(); return; }
            var exporting = key is "Excel" or "Export";
            var subnet = vm.Current;
            var database = vm.IsOpen ? vm.Data.Path : "";
            if (exporting && subnet == null) return;
            var ext = key switch { "Excel" => "xlsx", "Import" or "Export" => "csv", _ => "subnetly" };
            var type = new FilePickerFileType(ext) { Patterns = [$"*.{ext}"] };
            string? source = null;
            if (key is "Open" or "Import")
            {
                var pick = await StorageProvider.OpenFilePickerAsync(new() { Title = T(key), FileTypeFilter = [type] });
                source = pick.FirstOrDefault()?.TryGetLocalPath();
                if (source == null) return;
                if (key == "Open") { await OpenDatabase(source); return; }
                if (key == "Import")
                {
                    using var reader = File.OpenText(source);
                    vm.Data.Change(() => vm.Data.Import(vm.Current!, Csv.Read(reader), preserveDetails: true));
                    Build();
                    return;
                }
            }
            ExcelOptions? options = null;
            string titleKey = "Cidr";
            if (key == "Excel")
            {
                if (await ChooseExcelLayout() is not { } selection) return;
                (options, titleKey) = selection;
            }
            var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = T(key),
                DefaultExtension = ext,
                FileTypeChoices = [type],
                SuggestedFileName = key == "Excel" ? Path.GetFileNameWithoutExtension(database) + ".xlsx" : exporting ? $"Subnetly-{subnet!.Net.ToString().Replace('/', '-')}.{ext}" : null
            });
            var path = file?.TryGetLocalPath();
            if (path == null) return;
            switch (key)
            {
                case "New": vm.Open(new Store(path, true)); Build(); break;
                case "SaveAs":
                    var destination = WorkbookImport.Destination(path);
                    if (File.Exists(destination) && destination != path)
                    {
                        var body = Stack(Label(T("ReplaceAsk")), Label(Path.GetFileName(destination)));
                        var prompt = Dialog("SaveAs", body);
                        body.Children.Add(Row(Btn("Cancel", () => prompt.Close(false)), Btn("Replace", () => prompt.Close(true), true)));
                        if (!await prompt.ShowDialog<bool>(this)) return;
                    }
                    var current = vm.Current?.Id;
                    vm.Open(vm.Data.SaveAs(destination));
                    if (current != null) vm.Select(vm.Data.Subnets().First(s => s.Id == current));
                    Build();
                    break;
                case "Excel":
                case "Export":
                    await Task.Run(() =>
                    {
                        using var sourceDb = new Store(database);
                        AddressExport.Save(path, sourceDb, key == "Excel" ? null : subnet, titleKey, options);
                    });
                    break;
            }
        }
        catch (Exception ex) { Error(this, ex); }
    }
}
