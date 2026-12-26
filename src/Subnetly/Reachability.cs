using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    public sealed class Signal : ObservableObject
    {
        IBrush? brush;
        public IBrush? Brush
        {
            get => brush;
            set
            {
                if (!SetProperty(ref brush, value)) return;
                OnPropertyChanged(nameof(Visible));
                OnPropertyChanged(nameof(Hint));
            }
        }
        public bool Visible => Brush != null;
        public string Hint => T(Brush == Brushes.Gray ? "NoReply" : "Online");
    }

    readonly Dictionary<long, Signal> signals = [];
    readonly SolidColorBrush online = new(Color.Parse("#13A45D"));
    readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromMilliseconds(70) };
    CancellationTokenSource? checkingDevices;
    Button? checkButton;
    Subnet? signalSubnet;
    int checkedCount;
    internal Func<System.Net.IPAddress, CancellationToken, Task<bool>> Echo { get; set; } = LocalNetwork.Responds;

    void ResetSignals()
    {
        checkingDevices?.Cancel();
        checkingDevices = null;
        pulse.Stop();
        signals.Clear();
        signalSubnet = null;
        checkButton = null;
    }

    Signal? Indicator(Subnet subnet, Entry entry)
    {
        if (Workspace.Effective(subnet, entry) == State.Available) return null;
        if (!signals.TryGetValue(entry.Address, out var signal)) signals[entry.Address] = signal = new();
        return signal;
    }

    static Control WithIndicator(Control text, Signal? source = null)
    {
        var panel = new DockPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var lamp = new Border
        {
            Width = 7,
            Height = 7,
            CornerRadius = new(4),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0)
        };
        if (source == null) panel.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (source == null) lamp.Bind(DataContextProperty, new Binding(nameof(AddressRow.Indicator)));
        else lamp.DataContext = source;
        lamp.Bind(BackgroundProperty, new Binding(nameof(Signal.Brush)));
        lamp.Bind(IsVisibleProperty, new Binding(nameof(Signal.Visible)) { FallbackValue = false });
        lamp.Bind(ToolTip.TipProperty, new Binding(nameof(Signal.Hint)));
        Attach(panel, lamp, Dock.Left);
        panel.Children.Add(text);
        return panel;
    }

    Button CheckButton(Subnet subnet)
    {
        if (signalSubnet != subnet) ResetSignals();
        signalSubnet = subnet;
        checkButton = Btn("CheckDevices", () =>
        {
            if (checkingDevices != null) checkingDevices.Cancel();
            else CheckDevices(subnet);
        });
        ToolTip.SetTip(checkButton, T("CheckHint"));
        UpdateCheckButton();
        return checkButton;
    }

    void UpdateCheckButton()
    {
        if (checkButton == null) return;
        checkButton.IsEnabled = checkingDevices != null || vm.Data.Occupied(signalSubnet!, limit: 1).Any();
        checkButton.Content = checkingDevices == null ? T("CheckDevices") : $"{T("Cancel")} ({checkedCount})";
    }

    async void CheckDevices(Subnet subnet)
    {
        using var stop = new CancellationTokenSource();
        checkingDevices = stop;
        pulse.Stop();
        checkedCount = 0;
        foreach (var signal in signals.Values) signal.Brush = null;
        try
        {
            UpdateCheckButton();
            // Read only saved non-idle addresses and the gateway, never enumerate the CIDR.
            IEnumerable<Entry> Registered()
            {
                for (long offset = 0; ; offset += 256)
                {
                    var page = vm.Data.Occupied(subnet, offset, 256).ToArray();
                    foreach (var entry in page) yield return entry;
                    if (page.Length < 256) yield break;
                }
            }
            foreach (var batch in Registered().Chunk(8))
            {
                var replies = await Task.WhenAll(batch.Select(async e =>
                {
                    try { return await Echo(System.Net.IPAddress.Parse(e.IP), stop.Token); }
                    catch (Exception) when (!stop.IsCancellationRequested) { return false; }
                }));
                stop.Token.ThrowIfCancellationRequested();
                for (int i = 0; i < batch.Length; i++)
                {
                    var signal = Indicator(subnet, batch[i])!;
                    signal.Brush = replies[i] ? online : Brushes.Gray;
                    if (replies[i] && !pulse.IsEnabled) pulse.Start();
                }
                checkedCount += batch.Length;
                UpdateCheckButton();
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception e) { if (!stop.IsCancellationRequested) Error(this, e); }
        finally
        {
            if (checkingDevices == stop)
            {
                checkingDevices = null;
                UpdateCheckButton();
            }
        }
    }
}
