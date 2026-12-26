using System.Net;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    static string ProtocolName(NatProtocol protocol) => T(protocol == NatProtocol.Rfc3489 ? "Nat3489" : "Nat5780");

    static Control NatResult(StunServer server, NatProtocol protocol, NatReport report)
    {
        var heading = new DockPanel();
        var host = Label(server.ToString());
        host.Margin = new(12, 0, 0, 0);
        host.Opacity = .76;
        host.TextAlignment = TextAlignment.Right;
        ToolTip.SetTip(host, server.ToString());
        Attach(heading, Label(ProtocolName(protocol), 15, true), Dock.Left);
        heading.Children.Add(host);
        var panel = Stack(heading);
        panel.Spacing = 6;
        void Fact(string key, string value, bool bold = false)
        {
            var row = new Grid { ColumnDefinitions = new("138,*"), ColumnSpacing = 8 };
            var name = Label(T(key));
            name.Opacity = .76;
            var result = new SelectableTextBlock
            {
                Text = value,
                TextWrapping = TextWrapping.Wrap,
                FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal
            };
            Grid.SetColumn(result, 1);
            row.Children.Add(name);
            row.Children.Add(result);
            panel.Children.Add(row);
        }
        if (protocol == NatProtocol.Rfc3489) Fact("NatType", T($"Nat{report.Type}"), true);
        else
        {
            Fact("NatMapping", T($"Nat{report.Mapping}"), true);
            Fact("NatFiltering", T($"Nat{report.Filtering}"), true);
        }
        if (report.Local != null) Fact("NatLocal", report.Local.ToString());
        if (report.Mapped != null) Fact("NatMapped", report.Mapped.ToString());
        return Box(panel);
    }

    internal void ShowNatTester(Func<IPEndPoint, NatProtocol, CancellationToken, Task<NatReport>>? test = null)
    {
        test ??= NatTest.Run;
        var server = new ComboBox
        {
            ItemsSource = new[] { T("NatAuto"), T("Custom") }.Concat(StunServer.Presets)
                .Append("stunserver2025.stunprotocol.org:3478").Distinct().ToArray(),
            MaxDropDownHeight = 320,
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
        var body = Stack(choices, custom);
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
            custom.IsVisible = server.SelectedIndex == 1;
            Reset();
            if (custom.IsVisible) custom.Focus();
        };
        standard.SelectionChanged += (_, _) => Reset();
        custom.TextChanging += (_, _) => Reset();
        start.Click += async (_, _) =>
        {
            if (running != null) return;
            Reset();
            var automatic = server.SelectedIndex == 0;
            var chosen = automatic ? null : StunServer.Parse(custom.IsVisible ? Value(custom) : server.SelectedItem as string ?? "");
            if (!automatic && chosen == null)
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
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
            if (automatic) budget.CancelAfter(TimeSpan.FromSeconds(40));
            NatProtocol[] protocols = standard.SelectedIndex switch
            {
                1 => [NatProtocol.Rfc3489],
                2 => [NatProtocol.Rfc5780],
                _ => [NatProtocol.Rfc3489, NatProtocol.Rfc5780]
            };
            var slots = protocols.ToDictionary(p => p, _ => new ContentControl { IsVisible = false });
            foreach (var slot in slots.Values) results.Children.Add(slot);
            try
            {
                void Starting(StunServer host, NatProtocol? protocol)
                {
                    var stage = protocol == null ? T("NatResolving") : string.Format(T("NatTesting"), ProtocolName(protocol.Value));
                    Status($"{stage}    {host}");
                }
                void Display(StunServer host, NatProtocol protocol, NatReport report)
                {
                    var slot = slots[protocol];
                    slot.Content = NatResult(host, protocol, report);
                    slot.IsVisible = true;
                }
                await NatSession.Run(automatic ? StunServer.Candidates() : [chosen!], protocols, test,
                    Starting, Display, budget.Token);
            }
            catch (OperationCanceledException) when (budget.IsCancellationRequested) { }
            finally
            {
                if (token.IsCancellationRequested) Status(T("NatCancelled"));
                else
                {
                    status.IsVisible = false;
                    foreach (var (protocol, slot) in slots)
                    {
                        if (slot.IsVisible) continue;
                        slot.Content = Box(Row(Label(ProtocolName(protocol), 15, true), Label(T("NatFailed"))));
                        slot.IsVisible = true;
                    }
                }
                running = null;
                choices.IsEnabled = custom.IsEnabled = start.IsVisible = true;
                cancel.IsVisible = progress.IsIndeterminate = progress.IsVisible = false;
            }
        };
        _ = dialog.ShowDialog(this);
    }
}
