using System.Net;
using System.Net.NetworkInformation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Subnetly.Tests;

public class DiscoveryTests
{
    sealed class Adapter : NetworkInterface
    {
        public override string Name => "utun3";
    }

    [AvaloniaFact]
    public void OnlyCustomShowsInputAndPingVisitsRegisteredAddressesOnce()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "demo.subnetly"), true);
            db.Save(new(0, "one", "", new("10.0.0.0/24"), "10.0.0.1"));
            db.Save(new(0, "two", "", new("192.168.100.0/24"), "192.168.100.1"));
            db.Save(new(0, "three", "", new("10.111.241.0/24"), "10.111.241.1"));
            var calls = new List<string>();
            var window = new MainWindow(new Workspace(db))
            {
                Echo = (address, _) => { calls.Add(address.ToString()); return Task.FromResult(true); }
            };
            window.Show();
            try
            {
                window.ShowDiscovery([new(new Adapter(), IPAddress.Parse("10.0.0.5"), new("10.0.0.0/24"), "10.0.0.1", "10.0.0.2")],
                    _ => Task.FromResult("192.168.100.0/24 dev utun3"));
                var dialog = window.OwnedWindows.Single();
                var controls = dialog.GetLogicalDescendants();
                var combo = controls.OfType<ComboBox>().Single(c => c.Items.Contains(Texts.T("Custom")));
                var input = controls.OfType<TextBox>().Single();
                var ping = controls.OfType<Button>().Single(b => Equals(b.Content, Texts.T("Ping")));
                Assert.False(input.IsVisible);
                combo.SelectedIndex = 1;
                Assert.Equal("192.168.100.0/24", combo.SelectedItem);
                Assert.False(input.IsVisible);
                combo.SelectedIndex = 2;
                Assert.True(input.IsVisible);
                input.Text = "10.111.241.0/24, invalid";
                Assert.False(ping.IsEnabled);
                input.Text = "10.111.241.0/24, 192.168.100.0/24, 10.111.241.3/24";
                Assert.True(ping.IsEnabled);
                Assert.Empty(calls);
                ping.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(["10.111.241.1", "192.168.100.1"], calls.Order().ToArray());
                combo.SelectedIndex = 0;
                Assert.False(input.IsVisible);
                Assert.False(db.CanUndo);
                dialog.Close();
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }
}
