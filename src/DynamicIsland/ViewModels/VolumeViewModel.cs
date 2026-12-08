using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicIsland.Services;

namespace DynamicIsland.ViewModels;

/// <summary>Speaker icon variants; the view maps them to glyphs.</summary>
public enum VolumeIconState
{
    Muted,
    Off,
    Low,
    Medium,
    High,
}

/// <summary>Volume column of the expanded island. All state changes happen on the UI thread.</summary>
public sealed partial class VolumeViewModel : ObservableObject
{
    private readonly IVolumeService _volume;
    private readonly IUiDispatcher _ui;

    // True while state coming from the service is applied: such changes must not be sent back to it.
    private bool _applying;

    public VolumeViewModel(IVolumeService volume, IUiDispatcher ui)
    {
        _volume = volume;
        _ui = ui;

        // Same ordering scheme as MediaViewModel: subscribe first, then queue the current value.
        // App-lifetime singleton: never unsubscribes.
        _volume.VolumeChanged += OnVolumeChanged;
        var current = _volume.Current;
        _ui.Post(() => Apply(current));
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleMuteCommand))]
    public partial bool HasDevice { get; private set; }

    /// <summary>Scalar volume 0..1, bound two-way to the slider.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconState))]
    public partial double Level { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconState))]
    public partial bool IsMuted { get; private set; }

    public VolumeIconState IconState => IsMuted ? VolumeIconState.Muted
        : Level <= 0 ? VolumeIconState.Off
        : Level < 0.34 ? VolumeIconState.Low
        : Level < 0.67 ? VolumeIconState.Medium
        : VolumeIconState.High;

    // Our own changes are not echoed back by the service, so the state is updated right here.
    [RelayCommand(CanExecute = nameof(HasDevice))]
    private void ToggleMute()
    {
        IsMuted = !IsMuted;
        _volume.SetMuted(IsMuted);
    }

    partial void OnLevelChanged(double value)
    {
        if (_applying)
            return;

        _volume.SetLevel((float)value);

        // Like the Windows volume flyout: moving the slider unmutes.
        if (IsMuted && value > 0)
        {
            IsMuted = false;
            _volume.SetMuted(false);
        }
    }

    // Background thread, under the service lock: only queue work.
    private void OnVolumeChanged(object? sender, VolumeInfo? info) => _ui.Post(() => Apply(info));

    private void Apply(VolumeInfo? info)
    {
        _applying = true;
        try
        {
            HasDevice = info is not null;
            if (info is null)
                return; // keep the last values; the column is hidden anyway

            Level = info.Level;
            IsMuted = info.IsMuted;
        }
        finally
        {
            _applying = false;
        }
    }
}
