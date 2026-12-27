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
        var check = CheckButton(s);
        var commands = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        check.Margin = new Thickness(0, 0, 9, 0);
        commands.Children.Add(check);
        if (vm.Table)
        {
            var paste = Btn("PasteTitle", () => _ = PasteTable(true));
            paste.Margin = new(0, 0, 9, 0);
            ToolTip.SetTip(paste, Hint("PasteTable"));
            commands.Children.Add(paste);
        }
        commands.Children.Add(Row(modes, more));
        Attach(heading, commands, Dock.Right);
        heading.SizeChanged += (_, _) =>
        {
            var compact = heading.Bounds.Width < 455;
            DockPanel.SetDock(commands, compact ? Dock.Bottom : Dock.Right);
            commands.Margin = new Thickness(0, compact ? 6 : 0, 0, 0);
        };
        var title = Label(string.IsNullOrWhiteSpace(s.Name) ? net.ToString() : s.Name, 21, true);
        title.Margin = new(0, 0, 10, 0);
        title.TextWrapping = TextWrapping.Wrap;
        heading.Children.Add(title);

        // Keep mixed CJK and Latin glyphs on the same typographic baseline.
        var caption = string.IsNullOrWhiteSpace(s.Name) ? "" : net.ToString();
        if (!string.IsNullOrWhiteSpace(s.Notes))
            caption = caption.Length == 0 ? s.Notes : $"{caption}    {s.Notes}";
        var subtitle = new SelectableTextBlock
        {
            Text = caption,
            FontSize = 14,
            Opacity = .82,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = caption.Length > 0
        };
        var identity = Stack(heading, subtitle);
        identity.Spacing = 1;

        static Control Fact(string key, string value)
        {
            var caption = Label(T(key), 12);
            caption.Opacity = .72;
            var row = Row(caption, Label(value, 13, true));
            row.Spacing = 6;
            return row;
        }
        var network = Fact("Network", Ip(net.Start));
        var broadcast = Fact("Broadcast", Ip(net.End));
        var toggle = new Button
        {
            Content = T("SubnetDetails"),
            Padding = new(6, 2),
            Background = Brushes.Transparent,
            BorderThickness = new(0),
            FontSize = 12
        };
        var facts = Flow(Fact("AddressRange", $"{Ip(net.First)} – {Ip(net.Last)}"),
            Fact("Gateway", s.Gateway.DefaultIfBlank()), Fact("Vlan", s.Vlan.DefaultIfBlank()),
            toggle, network, broadcast);
        double fullWidth = 0;
        void Update()
        {
            // Measure all facts once while visible, including localized labels and margins.
            if (fullWidth == 0)
            {
                foreach (var fact in facts.Children.Where(c => c != toggle))
                {
                    fact.Measure(Size.Infinity);
                    fullWidth += fact.DesiredSize.Width;
                }
            }
            bool fits = facts.Bounds.Width >= fullWidth;
            toggle.IsVisible = !fits;
            toggle.Content = T(showDetails ? "LessDetails" : "SubnetDetails");
            network.IsVisible = broadcast.IsVisible = fits || showDetails;
        }
        facts.SizeChanged += (_, _) => Update();
        toggle.Click += (_, _) => { showDetails = !showDetails; Update(); };
        var body = Stack(identity, facts);
        body.Spacing = 6;
        return new Border { Child = body, BorderBrush = Line, BorderThickness = new(0, 0, 0, 1) };
    }
}
