using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    internal static ScrollViewer ReorderList<TItem>(List<TItem> items, Func<TItem, Control> content, Action? finished = null)
    {
        const double pitch = 42;
        var canvas = new Canvas { Height = items.Count * pitch, ClipToBounds = true };
        var scroll = new ScrollViewer { Content = canvas, Height = Math.Clamp(canvas.Height, 64, 220) };
        var rows = new List<DockPanel>();
        void Position()
        {
            for (int i = 0; i < rows.Count; i++) Canvas.SetTop(rows[i], i * pitch);
        }
        canvas.SizeChanged += (_, _) =>
        {
            foreach (var row in rows) row.Width = canvas.Bounds.Width;
        };
        foreach (var item in items)
        {
            var row = new DockPanel { Height = pitch - 4 };
            var handle = new Border
            {
                Width = 32,
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.SizeNorthSouth),
                Child = new Border
                {
                    IsHitTestVisible = false,
                    Background = Tint,
                    CornerRadius = new(6, 0, 0, 6),
                    Child = new PathIcon
                    {
                        Opacity = .65,
                        Width = 9,
                        Height = 15,
                        Data = Geometry.Parse("M0 0h3v3h-3z M6 0h3v3h-3z M0 6h3v3h-3z M6 6h3v3h-3z M0 12h3v3h-3z M6 12h3v3h-3z")
                    }
                }
            };
            var surface = (Border)handle.Child;
            ToolTip.SetTip(handle, T("Drag"));
            Attach(row, handle, Dock.Left);
            var body = content(item);
            if (body is Button button)
            {
                button.Background = Tint;
                button.BorderThickness = new(0);
                button.CornerRadius = new(0, 6, 6, 0);
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                button.VerticalAlignment = VerticalAlignment.Stretch;
                button.Padding = new(8, 0);
            }
            else if (body is Border border)
            {
                border.BorderThickness = new(0);
                border.CornerRadius = new(0, 6, 6, 0);
            }
            handle.PointerEntered += (_, _) => { if (row.ZIndex == 0) surface.Background = Line; };
            handle.PointerExited += (_, _) => { if (row.ZIndex == 0) surface.Background = Tint; };
            row.Children.Add(body);
            canvas.Children.Add(row);
            rows.Add(row);
            double grab = 0;
            bool changed = false;
            handle.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed) return;
                grab = e.GetPosition(row).Y;
                changed = false;
                row.ZIndex = 1;
                row.Opacity = .87;
                surface.Background = Brush.Parse("#50808080");
                e.Pointer.Capture(handle);
            };
            handle.PointerMoved += (_, e) =>
            {
                if (e.Pointer.Captured != handle) return;
                var viewportY = e.GetPosition(scroll).Y;
                if (viewportY < 20 || viewportY > scroll.Bounds.Height - 20)
                    scroll.Offset += new Vector(0, viewportY < 20 ? -16 : 16);
                var top = Math.Clamp(e.GetPosition(canvas).Y - grab, 0, canvas.Height - pitch);
                int from = rows.IndexOf(row);
                int to = Math.Clamp((int)Math.Round(top / pitch), 0, rows.Count - 1);
                if (from != to)
                {
                    rows.RemoveAt(from);
                    rows.Insert(to, row);
                    var moving = items[from];
                    items.RemoveAt(from);
                    items.Insert(to, moving);
                    changed = true;
                    Position();
                }
                Canvas.SetTop(row, top);
            };
            handle.PointerReleased += (_, e) =>
            {
                if (e.Pointer.Captured == handle) e.Pointer.Capture(null);
            };
            handle.PointerCaptureLost += (_, _) =>
            {
                row.ZIndex = 0;
                row.Opacity = 1;
                surface.Background = Tint;
                Position();
                if (changed) finished?.Invoke();
            };
        }
        Position();
        return scroll;
    }

    private sealed record SubnetGroup(string Name, List<Subnet> Subnets);

    void Arrange()
    {
        var original = vm.Data.Subnets();
        var groups = original.GroupBy(s => s.Folder).Select(g => new SubnetGroup(g.Key, g.ToList())).ToList();
        string GroupName(SubnetGroup group) => group.Name == "" ? T("Ungrouped") : group.Name;
        var subnets = new ContentControl();
        var selected = groups.FirstOrDefault(g => g.Name == vm.Current?.Folder) ?? groups.First();
        var heading = Label(GroupName(selected), 13, true);
        var buttons = new Dictionary<SubnetGroup, Button>();
        void Select(SubnetGroup group)
        {
            foreach (var (item, button) in buttons)
            {
                var active = item == group;
                button.Background = active ? Brush.Parse("#384165DC") : Tint;
                button.Content = (active ? "✓  " : "") + GroupName(item);
                button.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
            }
            heading.Text = GroupName(group);
            subnets.Content = ReorderList(group.Subnets, subnet => Box(Label(
                string.IsNullOrWhiteSpace(subnet.Name) ? subnet.Net.ToString() : $"{subnet.Name}   ·   {subnet.Net}"), 8));
        }
        var groupList = ReorderList(groups, group =>
        {
            var button = Btn("Group", () => Select(group));
            buttons[group] = button;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            return button;
        });
        Select(selected);
        Form("Arrange", Stack(Label(T("ArrangeHint")), Label(T("Group"), 13, true), groupList, heading, subnets), () =>
        {
            var ordered = groups.SelectMany(g => g.Subnets).ToList();
            if (!ordered.Select(s => s.Id).SequenceEqual(original.Select(s => s.Id)))
                vm.Data.Change(() => vm.Data.Reorder(ordered));
            sort = 0;
        });
    }

    private sealed class FieldDraft(string? original, string name, string[] options)
    {
        public string? Original { get; } = original;
        public string Name { get; set; } = name;
        public string[] Options { get; set; } = options;
    }

    void Fields()
    {
        var fields = vm.Data.Parameters().Select(p => new FieldDraft(p.Name, p.Name, p.Options)).ToList();
        var list = new ContentControl();
        var editor = new ContentControl();
        var labels = new Dictionary<FieldDraft, Button>();
        void Select(FieldDraft draft)
        {
            var panel = Stack();
            var name = Field(panel, "Name", draft.Name);
            var options = Field(panel, "Options", string.Join(Environment.NewLine, draft.Options));
            options.AcceptsReturn = true;
            options.VerticalContentAlignment = VerticalAlignment.Top;
            options.MinHeight = 86;
            name.TextChanged += (_, _) =>
            {
                draft.Name = Value(name);
                if (labels.TryGetValue(draft, out var label)) label.Content = draft.Name == "" ? T("NewField") : draft.Name;
            };
            options.TextChanged += (_, _) => draft.Options = Value(options).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            panel.Children.Add(Btn("RemoveField", () =>
            {
                int index = fields.IndexOf(draft);
                fields.RemoveAt(index);
                Render();
                if (fields.Count == 0) editor.Content = null;
                else Select(fields[Math.Min(index, fields.Count - 1)]);
            }));
            editor.Content = panel;
        }
        void Render()
        {
            labels.Clear();
            list.Content = ReorderList(fields, draft =>
            {
                var button = Btn("Edit", () => Select(draft));
                button.Content = draft.Name == "" ? T("NewField") : draft.Name;
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                labels[draft] = button;
                return button;
            });
        }
        Render();
        if (fields.Count > 0) Select(fields[0]);
        Form("Fields", Stack(Label(T("ArrangeHint")), list, Btn("NewField", () =>
        {
            var draft = new FieldDraft(null, "", []);
            fields.Add(draft);
            Render();
            Select(draft);
        }), editor), () => vm.Data.Change(() => vm.Data.UpdateParameters(
            fields.Select(f => (f.Original, new Parameter(f.Name, f.Options))).ToList())));
    }
}
