using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicIsland.Services;

namespace DynamicIsland.ViewModels;

/// <summary>
/// App-level menu, shared by the pill's context menu and the tray icon's menu.
/// </summary>
public sealed partial class AppMenuViewModel : ObservableObject
{
    private readonly IAppLifetime _lifetime;
    private readonly IAutostartService _autostart;

    public AppMenuViewModel(IAppLifetime lifetime, IAutostartService autostart)
    {
        _lifetime = lifetime;
        _autostart = autostart;
        RefreshAutostart();
    }

    /// <summary>A copy of the registry state; call <see cref="RefreshAutostart"/> when a menu opens.</summary>
    [ObservableProperty]
    public partial bool IsAutostartEnabled { get; private set; }

    /// <summary>Re-reads the autostart state (it can change outside the app, e.g. in Task Manager).</summary>
    public void RefreshAutostart() => IsAutostartEnabled = _autostart.IsEnabled;

    [RelayCommand]
    private void ToggleAutostart()
    {
        if (_autostart.IsEnabled)
            _autostart.Disable();
        else
            _autostart.Enable();

        RefreshAutostart(); // show what the registry really says, even if the write failed
    }

    [RelayCommand]
    private void Exit() => _lifetime.Shutdown();
}
