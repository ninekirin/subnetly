using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    internal async void ReportFailedUpdate()
    {
        var body = Stack(new TextBlock { Text = T("InstallFailed"), TextWrapping = TextWrapping.Wrap });
        var dialog = Dialog("CheckUpdates", body);
        body.Children.Add(Btn("Close", dialog.Close));
        await dialog.ShowDialog(this);
    }

    CancellationTokenSource? backgroundCheck;

    internal async Task CheckUpdates(bool automatic)
    {
        if (!IsVisible || !IsEnabled) return;
        if (!automatic)
        {
            backgroundCheck?.Cancel();
            await ShowUpdate(null, ReleaseUpdate.Latest);
            return;
        }
        if (!vm.Options.AutoCheck || DateTimeOffset.UtcNow - vm.Options.CheckedAt < TimeSpan.FromDays(1)) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        backgroundCheck = timeout;
        try
        {
            var update = await ReleaseUpdate.Latest(vm.Options.UseSystemProxy, timeout.Token);
            if (timeout.IsCancellationRequested || !IsVisible || !IsEnabled || !vm.Options.AutoCheck) return;
            vm.MarkChecked();
            if (update != null) await ShowUpdate(update, ReleaseUpdate.Latest);
        }
        catch (Exception) { /* Startup checks are silent when offline. */ }
        finally { backgroundCheck = null; }
    }

    internal async Task ShowUpdate(ReleaseUpdate? update, Func<bool, CancellationToken, Task<ReleaseUpdate?>> latest)
    {
        var title = Label($"Subnetly  {ReleaseUpdate.Current}", 17, true);
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var proxy = new ComboBox
        {
            ItemsSource = new[] { T("SystemProxy"), T("DirectConnection") },
            SelectedIndex = vm.Options.UseSystemProxy ? 0 : 1,
            MinWidth = 188
        };
        var progress = new ProgressBar { IsIndeterminate = true, IsVisible = false };
        var retry = Btn("RetryCheck", () => { });
        var install = Btn("InstallUpdate", () => { }, true);
        var body = Stack(title, message, progress, Row(Label(T("UpdateConnection")), proxy, retry), install);
        var dialog = Dialog("CheckUpdates", body, 520);
        using var cancel = new CancellationTokenSource();
        CancellationTokenSource? pending = null;
        dialog.Closed += (_, _) => cancel.Cancel();
        void Display(string key)
        {
            title.Text = $"Subnetly  {ReleaseUpdate.Current}" + (update == null ? "" : $"  →  {update.Version}");
            install.IsVisible = update != null;
            message.Text = T(key);
            progress.IsVisible = key == "Checking";
            retry.IsEnabled = !progress.IsVisible;
        }

        async Task Check()
        {
            pending?.Cancel();
            using var request = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            pending = request;
            request.CancelAfter(TimeSpan.FromSeconds(15));
            update = null;
            Display("Checking");
            try
            {
                var result = await latest(proxy.SelectedIndex == 0, request.Token).WaitAsync(request.Token);
                if (pending != request || cancel.IsCancellationRequested) return;
                vm.MarkChecked();
                update = result;
                Display(result == null ? "LatestInstalled" : "InstallHint");
            }
            catch (Exception)
            {
                if (pending == request && !cancel.IsCancellationRequested) Display("UpdateError");
            }
            finally { if (pending == request) pending = null; }
        }

        proxy.SelectionChanged += async (_, _) =>
        {
            if (proxy.SelectedIndex < 0 || cancel.IsCancellationRequested) return;
            try { vm.SetUpdateProxy(proxy.SelectedIndex == 0); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            await Check();
        };
        retry.Click += async (_, _) => await Check();
        Display(update == null ? "Checking" : "InstallHint");
        if (update == null) dialog.Opened += async (_, _) => await Check();
        var site = Btn("ReleasePage", () =>
        {
            try { Process.Start(new ProcessStartInfo(ReleaseUpdate.ReleasePage) { UseShellExecute = true }); }
            catch (Exception ex) { Error(dialog, ex); }
        });
        install.Click += async (_, _) =>
        {
            if (update == null || !await CanLeaveDocument(dialog)) return;
            var token = cancel.Token;
            proxy.IsEnabled = retry.IsEnabled = install.IsEnabled = false;
            try
            {
                progress.Value = 0;
                progress.IsIndeterminate = false;
                progress.IsVisible = true;
                message.Text = T("Downloading");
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(TimeSpan.FromMinutes(10));
                var report = new Progress<double>(value => progress.Value = value);
                var useProxy = proxy.SelectedIndex == 0;
                var release = update;
                await Task.Run(() => release.Install(useProxy, report, limit.Token));
                if (dialog.IsVisible) dialog.Close();
                closingApproved = true;
                Close();
            }
            catch (Exception)
            {
                if (!token.IsCancellationRequested) message.Text = T("InstallFailed");
            }
            finally
            {
                progress.IsVisible = false;
                progress.IsIndeterminate = true;
                proxy.IsEnabled = retry.IsEnabled = install.IsEnabled = true;
            }
        };

        body.Children.Add(Row(site, Btn("Close", dialog.Close)));
        await dialog.ShowDialog(this);
    }
}
