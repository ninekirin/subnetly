using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Subnetly.Texts;
using static Subnetly.Network;

namespace Subnetly;

public partial class MainWindow
{
    bool showDetails;
    bool showColumnFilter;

    static WrapPanel Flow(params Control[] items)
    {
        var panel = new WrapPanel();
        foreach (var item in items)
        {
            item.Margin = new Thickness(0, 0, 10, 6);
            item.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(item);
        }
        return panel;
    }

    Control AddressHeader(Subnet s)
    {
        var net = s.Net;
        var more = Btn("SubnetActions", () => { });
        more.Width = 34;
        more.Padding = new(0);
        more.HorizontalContentAlignment = HorizontalAlignment.Center;
        more.Content = new PathIcon
        {
            Width = 16,
            Height = 4,
            Data = Geometry.Parse("M0 2a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M7 2a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M14 2a2 2 0 1 0 4 0a2 2 0 1 0 -4 0")
        };
        ToolTip.SetTip(more, T("SubnetActions"));
        Avalonia.Automation.AutomationProperties.SetName(more, T("SubnetActions"));
        var edit = new MenuItem { Header = T("Edit") };
        var delete = new MenuItem { Header = T("Delete") };
        edit.Click += (_, _) => SubnetForm(s);
        delete.Click += (_, _) => DeleteSubnet(s);
        more.Flyout = new MenuFlyout { Items = { edit, delete } };

        var matrix = Btn("Grid", () => { vm.Table = false; ShowAddresses(); }, !vm.Table);
        var table = Btn("Table", () => { vm.Table = true; ShowAddresses(); }, vm.Table);
        matrix.CornerRadius = new(6, 0, 0, 6);
        table.CornerRadius = new(0, 6, 6, 0);
        var modes = Row(matrix, table);
        modes.Spacing = 0;
        var heading = new DockPanel();
        Attach(heading, Row(modes, more), Dock.Right);
        var title = Label(string.IsNullOrWhiteSpace(s.Name) ? net.ToString() : s.Name, 21, true);
        ToolTip.SetTip(title, title.Text);
        var identity = Stack(title);
        identity.Spacing = 2;
        identity.Margin = new(0, 0, 10, 0);
        if (!string.IsNullOrWhiteSpace(s.Name)) identity.Children.Add(Label(net.ToString(), 14));
        heading.Children.Add(identity);

        static Control Fact(string key, string value)
        {
            var caption = Label(T(key), 12);
            caption.Opacity = .72;
            var row = Row(caption, Label(value, 13, true));
            row.Spacing = 6;
            return row;
        }
        var details = Stack(Flow(Fact("Network", Ip(net.Start)), Fact("Broadcast", Ip(net.End))));
        details.Spacing = 0;
        if (!string.IsNullOrWhiteSpace(s.Notes))
            details.Children.Add(new SelectableTextBlock { Text = s.Notes, TextWrapping = TextWrapping.Wrap, FontSize = 13 });
        details.IsVisible = showDetails;
        var toggle = new Button
        {
            Content = T("SubnetDetails"),
            Padding = new(6, 2),
            Background = Brushes.Transparent,
            BorderThickness = new(0),
            FontSize = 12
        };
        void Update() => toggle.Content = T(showDetails ? "LessDetails" : "SubnetDetails");
        Update();
        toggle.Click += (_, _) => { details.IsVisible = showDetails = !showDetails; Update(); };
        var facts = Flow(Fact("AddressRange", $"{Ip(net.First)} – {Ip(net.Last)}"),
            Fact("Gateway", s.Gateway.DefaultIfBlank()), Fact("Vlan", s.Vlan.DefaultIfBlank()), toggle);
        var body = Stack(heading, facts, details);
        body.Spacing = 6;
        return new Border { Child = body, BorderBrush = Line, BorderThickness = new(0, 0, 0, 1) };
    }
}
