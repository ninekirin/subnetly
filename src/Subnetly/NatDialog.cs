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
        if (report.Local != null && report.Mapped != null && report.Type == null && report.Mapping == null)
            Fact("NatTranslation", T(report.Local.Equals(report.Mapped) ? "NatUnchanged" : "NatTranslated"), true);
        if (report.Local != null) Fact("NatLocal", report.Local.ToString());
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
        var note = new TextBlock { Text = T("NatAutoInfo"), TextWrapping = TextWrapping.Wrap, FontSize = 13, Opacity = .75 };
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
            custom.IsVisible = server.SelectedIndex == 1;
            note.Text = T(server.SelectedIndex == 0 ? "NatAutoInfo" : "NatInfo");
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
            try
            {
                NatProtocol[] protocols = standard.SelectedIndex switch
                {
                    1 => [NatProtocol.Rfc3489],
                    2 => [NatProtocol.Rfc5780],
                    _ => [NatProtocol.Rfc3489, NatProtocol.Rfc5780]
                };
                var slots = protocols.ToDictionary(p => p, _ => new ContentControl { IsVisible = false });
                foreach (var slot in slots.Values) results.Children.Add(slot);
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
                status.IsVisible = false;
            }
            catch (OperationCanceledException) { Status(T(token.IsCancellationRequested ? "NatCancelled" : "NatLimit")); }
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
