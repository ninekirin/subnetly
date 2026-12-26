using System.Net;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    static string ProtocolName(NatProtocol protocol) => T(protocol == NatProtocol.Rfc3489 ? "Nat3489" : "Nat5780");

    static Control NatResult(NatProtocol protocol, NatReport report)
    {
        var panel = Stack(Label(ProtocolName(protocol), 15, true));
        panel.Spacing = 6;
        void Fact(string key, string value, bool bold = false)
        {
            var name = Label(T(key));
            name.Width = 148;
            name.Opacity = .76;
            panel.Children.Add(Row(name, new SelectableTextBlock
            {
                Text = value,
                FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal
            }));
        }
        if (report.Type != null) Fact("NatType", T($"Nat{report.Type}"), true);
        if (report.Mapping != null) Fact("NatMapping", T($"Nat{report.Mapping}"), true);
        if (report.Filtering != null) Fact("NatFiltering", T($"Nat{report.Filtering}"), true);
        Fact("NatLocal", report.Local.ToString());
        if (report.Mapped != null) Fact("NatMapped", report.Mapped.ToString());
        if (report.Issue != null)
            panel.Children.Add(new TextBlock { Text = T($"Nat{report.Issue}"), TextWrapping = TextWrapping.Wrap, FontSize = 13 });
        return Box(panel);
    }

    internal void ShowNatTester(Func<IPEndPoint, NatProtocol, CancellationToken, Task<NatReport>>? test = null)
    {
        test ??= NatTest.Run;
        var server = new ComboBox
        {
            ItemsSource = StunServer.Presets.Append(T("Custom")).ToArray(),
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var standard = new ComboBox
        {
            ItemsSource = new[] { T("NatBoth"), T("Nat3489"), T("Nat5780") },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var choices = new Grid { ColumnDefinitions = new("*,165"), ColumnSpacing = 12 };
        choices.Children.Add(Stack(Label(T("NatServer")), server));
        var mode = Stack(Label(T("NatProtocol")), standard);
        Grid.SetColumn(mode, 1);
        choices.Children.Add(mode);
        var custom = new TextBox { IsVisible = false, Watermark = T("NatHint") };
        var results = Stack();
        var status = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        var progress = new ProgressBar { Height = 4, IsVisible = false };
        var note = new TextBlock { Text = T("NatInfo"), TextWrapping = TextWrapping.Wrap, FontSize = 13, Opacity = .75 };
        var body = Stack(choices, custom, note);
        var dialog = Dialog("NatTester", body, 570);
        CancellationTokenSource? running = null;
        var start = Btn("NatStart", () => { }, true);
        var cancel = Btn("Cancel", () => running?.Cancel());
        cancel.IsVisible = false;
        body.Children.Add(Flow(start, cancel, Btn("Close", dialog.Close)));
        body.Children.Add(status);
        body.Children.Add(progress);
        body.Children.Add(results);
        dialog.Closed += (_, _) => running?.Cancel();

        void Reset()
        {
            results.Children.Clear();
            status.IsVisible = false;
        }
        void Status(string text)
        {
            status.Text = text;
            status.IsVisible = true;
        }
        server.SelectionChanged += (_, _) =>
        {
            custom.IsVisible = server.SelectedIndex == StunServer.Presets.Length;
            Reset();
            if (custom.IsVisible) custom.Focus();
        };
        standard.SelectionChanged += (_, _) => Reset();
        custom.TextChanging += (_, _) => Reset();
        start.Click += async (_, _) =>
        {
            if (running != null) return;
            Reset();
            var chosen = StunServer.Parse(custom.IsVisible ? Value(custom) : server.SelectedItem as string ?? "");
            if (chosen == null)
            {
                Status(T("NatInvalid"));
                custom.Focus();
                return;
            }
            using var source = new CancellationTokenSource();
            running = source;
            var token = source.Token;
            choices.IsEnabled = custom.IsEnabled = start.IsVisible = false;
            cancel.IsVisible = progress.IsIndeterminate = progress.IsVisible = true;
            Status(T("NatResolving"));
            IPEndPoint? endpoint = null;
            try
            {
                using (var dns = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    dns.CancelAfter(TimeSpan.FromSeconds(5));
                    endpoint = await chosen.Resolve(dns.Token);
                }
                NatProtocol[] protocols = standard.SelectedIndex switch
                {
                    1 => [NatProtocol.Rfc3489],
                    2 => [NatProtocol.Rfc5780],
                    _ => [NatProtocol.Rfc3489, NatProtocol.Rfc5780]
                };
                foreach (var protocol in protocols)
                {
                    token.ThrowIfCancellationRequested();
                    Status(string.Format(T("NatTesting"), ProtocolName(protocol)));
                    var report = await test(endpoint, protocol, token);
                    token.ThrowIfCancellationRequested();
                    results.Children.Add(NatResult(protocol, report));
                }
                status.IsVisible = false;
            }
            catch (OperationCanceledException) { Status(T(token.IsCancellationRequested ? "NatCancelled" : "NatDns")); }
            catch (Exception ex) when (ex is SocketException or ArgumentException or IOException or NotSupportedException)
            {
                Status(T(endpoint == null ? "NatDns" : "NatNetwork"));
            }
            finally
            {
                running = null;
                choices.IsEnabled = custom.IsEnabled = start.IsVisible = true;
                cancel.IsVisible = progress.IsIndeterminate = progress.IsVisible = false;
            }
        };
        _ = dialog.ShowDialog(this);
    }
}
