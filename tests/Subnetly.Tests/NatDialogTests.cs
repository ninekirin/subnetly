using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Interactivity;
using System.Net;
using static Subnetly.Texts;

namespace Subnetly.Tests;

public class NatDialogTests
{
    [AvaloniaFact]
    public async Task ToolboxIsAvailableWhenClosedAndDoesNotSendUntilRequested()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            using var vm = new Workspace(new Store(Path.Combine(temp.FullName, "test.subnetly"), true));
            vm.CloseFile();
            var window = new MainWindow(vm);
            window.Show();
            try
            {
                var tools = window.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, T("Tools")));
                var item = ((MenuFlyout)tools.Flyout!).Items.OfType<MenuItem>().Single(m => Equals(m.Header, T("NatTester")));
                Assert.True(item.IsEnabled);
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var dialog = window.OwnedWindows.Single();
                Assert.Equal(T("NatTester"), dialog.Title);
                Assert.False(dialog.GetLogicalDescendants().OfType<ProgressBar>().Single().IsVisible);
                dialog.Close();

                var calls = new List<(IPEndPoint, NatProtocol)>();
                var hold = false;
                var partial = false;
                var timeout = false;
                window.ShowNatTester(async (ep, protocol, ct) =>
                {
                    calls.Add((ep, protocol));
                    if (hold) await Task.Delay(Timeout.Infinite, ct);
                    if (timeout) return new(ep, Issue: NatIssue.Timeout);
                    if (partial && protocol == NatProtocol.Rfc5780)
                        return new(ep, ep, Mapping: Behavior.Address, Issue: NatIssue.Partial);
                    return protocol == NatProtocol.Rfc3489 ? new(ep, ep, NatType.Open) :
                        new(ep, ep, Mapping: Behavior.Independent, Filtering: Behavior.AddressPort);
                });
                dialog = window.OwnedWindows.Single();
                var controls = dialog.GetLogicalDescendants();
                void Click(string key) => controls.OfType<Button>().Single(b => Equals(b.Content, T(key)))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var input = controls.OfType<TextBox>().Single();
                var lists = controls.OfType<ComboBox>().ToArray();
                Assert.False(input.IsVisible);
                Assert.True(lists[0].ItemCount >= 3);
                Assert.Equal(T("NatAuto"), lists[0].SelectedItem);
                Assert.Contains("stun.voipgate.com:3478", lists[0].Items.Cast<string>());
                lists[0].SelectedIndex = lists[0].Items.IndexOf(T("Custom"));
                Assert.True(input.IsVisible);
                input.Text = "bad host:99999";
                Click("NatStart");
                Assert.Contains(controls.OfType<TextBlock>(), t => t.Text == T("NatInvalid"));
                Assert.Empty(calls);
                input.Text = "127.0.0.1:45678";
                Click("NatStart");
                var endpoint = new IPEndPoint(IPAddress.Loopback, 45678);
                Assert.Equal([(endpoint, NatProtocol.Rfc3489), (endpoint, NatProtocol.Rfc5780)], calls);
                Assert.Contains(controls.OfType<SelectableTextBlock>(), t => t.Text == "OpenInternet");
                foreach (var (label, value) in new[] { ("Mapping", "EndpointIndependent"), ("Filtering", "AddressAndPortDependent") })
                {
                    var name = controls.OfType<TextBlock>().Single(t => t.Text == label);
                    var row = Assert.IsType<Grid>(name.Parent);
                    Assert.Equal(value, row.Children.OfType<SelectableTextBlock>().Single().Text);
                }
                partial = true;
                Click("NatStart");
                Assert.Single(controls.OfType<TextBlock>(), t => t.Text == T("NatFailed"));
                Assert.Equal(3, controls.OfType<SelectableTextBlock>().Count());
                Assert.Contains(controls.OfType<SelectableTextBlock>(), t => t.Text == "OpenInternet");
                Assert.DoesNotContain(controls.OfType<TextBlock>(), t => t.Text == T("NatMapping"));
                timeout = true;
                Click("NatStart");
                Assert.Contains(controls.OfType<SelectableTextBlock>(), t => t.Text == "UDPBlocked");
                Assert.Single(controls.OfType<TextBlock>(), t => t.Text == T("NatFailed"));
                Assert.DoesNotContain(controls.OfType<TextBlock>(), t => t.Text == T("NatMapped"));
                lists[1].SelectedIndex = 2;
                Assert.Empty(controls.OfType<SelectableTextBlock>());
                hold = true;
                Click("NatStart");
                Assert.Equal(NatProtocol.Rfc5780, calls.Last().Item2);
                Assert.True(controls.OfType<ProgressBar>().Single().IsVisible);
                Click("Cancel");
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
                Assert.Contains(controls.OfType<TextBlock>(), t => t.Text == T("NatCancelled"));
                Assert.False(controls.OfType<ProgressBar>().Single().IsVisible);
                dialog.Close();
            }
            finally { window.Close(); }
        }
        finally { temp.Delete(true); }
    }
}
