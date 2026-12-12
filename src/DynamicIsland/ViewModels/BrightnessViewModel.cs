using CommunityToolkit.Mvvm.ComponentModel;
using DynamicIsland.Services;

namespace DynamicIsland.ViewModels;

/// <summary>Brightness column of the expanded island. All state changes happen on the UI thread.</summary>
public sealed partial class BrightnessViewModel : ObservableObject
{
    private readonly IBrightnessService _brightness;
    private readonly IUiDispatcher _ui;

    // True while state coming from the service is applied: such changes must not be sent back to it.
    private bool _applying;

    // Last percent known to the service (sent or received): the slider moves in fractions,
    // and only whole-percent changes are worth a WMI call.
    private int _lastPercent = -1;

    public BrightnessViewModel(IBrightnessService brightness, IUiDispatcher ui)
    {
        _brightness = brightness;
        _ui = ui;

        // Same ordering scheme as VolumeViewModel: subscribe first, then queue the current value.
        // App-lifetime singleton: never unsubscribes.
        _brightness.BrightnessChanged += OnBrightnessChanged;
        var current = _brightness.Current;
        _ui.Post(() => Apply(current));
    }

    [ObservableProperty]
    public partial bool HasDisplay { get; private set; }

    /// <summary>Brightness 0..1, bound two-way to the slider.</summary>
    [ObservableProperty]
    public partial double Level { get; set; }

    partial void OnLevelChanged(double value)
    {
        if (_applying)
            return;

        int percent = (int)Math.Round(Math.Clamp(value, 0, 1) * 100);
        if (percent == _lastPercent)
            return;

        _lastPercent = percent;
        _brightness.SetLevel(percent);
    }

    // Background thread, under the service lock: only queue work.
    private void OnBrightnessChanged(object? sender, BrightnessInfo? info) => _ui.Post(() => Apply(info));

    private void Apply(BrightnessInfo? info)
    {
        _applying = true;
        try
        {
            HasDisplay = info is not null;
            if (info is null)
                return; // keep the last value; the column is hidden anyway

            _lastPercent = info.Level;
            Level = info.Level / 100.0;
        }
        finally
        {
            _applying = false;
        }
    }
}
