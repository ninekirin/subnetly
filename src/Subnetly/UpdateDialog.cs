using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    bool checking;

    internal async Task CheckUpdates(bool automatic)
    {
        if (checking || !IsVisible || !IsEnabled) return;
        if (automatic && (!vm.Options.AutoCheck || DateTimeOffset.UtcNow - vm.Options.CheckedAt < TimeSpan.FromDays(1))) return;
        checking = true;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var update = await ReleaseUpdate.Latest(timeout.Token);
            if (!IsVisible || !IsEnabled) return;
            vm.MarkChecked();
            if (automatic && (update == null || !vm.Options.AutoCheck)) return;
            await ShowUpdate(update, false);
        }
        catch (Exception)
        {
            if (!automatic && IsVisible && IsEnabled) await ShowUpdate(null, true);
        }
        finally { checking = false; }
    }

    async Task ShowUpdate(ReleaseUpdate? update, bool failed)
    {
        var message = Label(failed ? T("UpdateError") : update == null ? T("LatestInstalled") : T("InstallHint"));
        message.TextWrapping = TextWrapping.Wrap;
        var body = Stack(Label(update == null ? $"Subnetly  {ReleaseUpdate.Current}" :
            $"Subnetly  {ReleaseUpdate.Current}  →  {update.Version}", 17, true), message);
        var dialog = Dialog("CheckUpdates", body, 490);
        using var cancel = new CancellationTokenSource();
        dialog.Closed += (_, _) => cancel.Cancel();
        var site = Btn("ReleasePage", () =>
        {
            try { Process.Start(new ProcessStartInfo(ReleaseUpdate.ReleasePage) { UseShellExecute = true }); }
            catch (Exception ex) { Error(dialog, ex); }
        });
        if (update != null)
        {
            var progress = new ProgressBar { IsIndeterminate = true, IsVisible = false };
            body.Children.Add(progress);
            string? installed = null;
            var install = Btn("InstallUpdate", () => { }, true);
            install.Click += async (_, _) =>
            {
                var token = cancel.Token;
                try
                {
                    if (installed != null)
                    {
                        var start = OperatingSystem.IsMacOS()
                            ? new ProcessStartInfo("/usr/bin/open") { ArgumentList = { "-n", installed } }
                            : new ProcessStartInfo(installed) { UseShellExecute = true };
                        Process.Start(start);
                        dialog.Close();
                        Close();
                        return;
                    }
                    var folders = await dialog.StorageProvider.OpenFolderPickerAsync(new() { Title = T("InstallFolder") });
                    if (folders.FirstOrDefault()?.TryGetLocalPath() is not string folder) return;
                    install.IsEnabled = false;
                    progress.IsVisible = true;
                    message.Text = T("Downloading");
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                    limit.CancelAfter(TimeSpan.FromMinutes(10));
                    installed = await update.Install(folder, limit.Token);
                    if (token.IsCancellationRequested) return;
                    message.Text = $"{T("Installed")}\n{installed}";
                    install.Content = T("LaunchNew");
                }
                catch (Exception)
                {
                    if (!token.IsCancellationRequested) message.Text = T("InstallFailed");
                }
                finally
                {
                    progress.IsVisible = false;
                    install.IsEnabled = true;
                }
            };
            body.Children.Add(install);
        }
        body.Children.Add(Row(site, Btn("Close", dialog.Close)));
        await dialog.ShowDialog(this);
    }
}
