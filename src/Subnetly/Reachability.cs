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
    readonly SolidColorBrush online = new(Color.Parse("#00E676"));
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
        var panel = new DockPanel { HorizontalAlignment = source == null ? HorizontalAlignment.Stretch : HorizontalAlignment.Center };
        var lamp = new Border
        {
            Width = source == null ? 10 : 7,
            Height = source == null ? 10 : 7,
            CornerRadius = new(6),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, source == null ? 8 : 2, 0)
        };
        if (source == null) lamp.Bind(DataContextProperty, new Binding(nameof(AddressRow.Indicator)));
        else lamp.DataContext = source;
        lamp.Bind(BackgroundProperty, new Binding(nameof(Signal.Brush)));
        lamp.Bind(IsVisibleProperty, new Binding(nameof(Signal.Visible)) { FallbackValue = false });
        lamp.Bind(ToolTip.TipProperty, new Binding(nameof(Signal.Hint)));
        Attach(panel, lamp, source == null ? Dock.Right : Dock.Left);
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
            await foreach (var replies in vm.Data.CheckRegistered([subnet], [subnet.Net], Echo, stop.Token))
            {
                foreach (var (entry, responded) in replies)
                {
                    var signal = Indicator(subnet, entry)!;
                    signal.Brush = responded ? online : Brushes.Gray;
                    if (responded && !pulse.IsEnabled) pulse.Start();
                }
                checkedCount += replies.Length;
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
