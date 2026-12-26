using Avalonia.Controls;
using Avalonia.Layout;
using static Subnetly.Texts;

namespace Subnetly;

public sealed partial class Store
{
    internal IEnumerable<(Subnet Subnet, Entry Item)> FindAcross(string query)
    {
        if (query.Length == 0) yield break;
        long? address = null;
        try { address = Network.Parse(query); }
        catch (FormatException) { }
        foreach (var s in Subnets())
        {
            if (address is long ip)
            {
                if (ip >= s.Net.Start && ip <= s.Net.End)
                    yield return (s, Entries(s, ip, ip).FirstOrDefault() ?? new Entry(ip));
            }
            else
                foreach (var e in Entries(s))
                    if (e.IP.Contains(query, StringComparison.Ordinal) || e.Host.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        e.Mac.Contains(query, StringComparison.OrdinalIgnoreCase)) yield return (s, e);
        }
    }
}

public partial class MainWindow
{
    void GlobalFind()
    {
        var input = new TextBox { Watermark = T("Search") };
        var results = Stack();
        var body = Stack(input, new ScrollViewer { Content = results, Height = 360 });
        var dialog = Dialog("GlobalFind", body, 690);
        int offset = 0;
        void Render()
        {
            if (!dialog.IsVisible || !vm.IsOpen) return;
            results.Children.Clear();
            var hits = vm.Data.FindAcross(Value(input)).Skip(offset).Take(51).ToArray();
            if (hits.Length == 0 && Value(input) != "") results.Children.Add(Label(T("NoHits")));
            foreach (var (s, item) in hits.Take(50))
            {
                var button = Btn("Open", () =>
                {
                    dialog.Close();
                    vm.Select(s);
                    vm.HideAvailable = false;
                    vm.Page = (item.Address - s.Net.Start) / 256;
                    vm.Query = item.IP;
                    filterText = "";
                    Build();
                    Inspect(s, item, false);
                });
                button.Content = Label($"{item.IP}    {item.Host}    {s.Folder}  ·  {s.Name}    {s.Net}    {T(Kind(s, item))}");
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                results.Children.Add(button);
            }
            var prev = Btn("Prev", () => { offset -= 50; Render(); });
            var next = Btn("Next", () => { offset += 50; Render(); });
            prev.IsEnabled = offset > 0;
            next.IsEnabled = hits.Length > 50;
            if (prev.IsEnabled || next.IsEnabled) results.Children.Insert(0, Row(prev, next));
        }
        input.TextChanged += (_, _) => { offset = 0; Render(); };
        dialog.Opened += (_, _) => input.Focus();
        _ = dialog.ShowDialog(this);
    }
}
