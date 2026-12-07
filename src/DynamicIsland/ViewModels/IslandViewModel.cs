using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicIsland.Services;

namespace DynamicIsland.ViewModels;

public sealed partial class IslandViewModel(IAppLifetime lifetime) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExpanded))]
    public partial bool IsHovered { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExpanded))]
    public partial bool IsMenuOpen { get; set; }

    /// <summary>
    /// The island stays expanded while hovered or while its context menu is open.
    /// Later stages add more reasons (new track, notification, ...).
    /// </summary>
    public bool IsExpanded => IsHovered || IsMenuOpen;

    [RelayCommand]
    private void Exit() => lifetime.Shutdown();
}
