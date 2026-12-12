using System.Windows;
using DynamicIsland.ViewModels;
using H.NotifyIcon;

namespace DynamicIsland.Views;

/// <summary>
/// Notification-area icon. Not part of any visual tree: <c>App</c> creates it with
/// <c>ForceCreate(false)</c> and disposes it explicitly on exit (otherwise a "ghost" icon stays
/// in the tray until the mouse passes over it).
/// </summary>
public partial class TrayIcon : TaskbarIcon
{
    private readonly AppMenuViewModel _menu;

    public TrayIcon(AppMenuViewModel menu)
    {
        _menu = menu;
        InitializeComponent();
        DataContext = menu;
    }

    // The registry is the source of truth: re-read it every time the menu opens.
    private void ContextMenu_Opened(object sender, RoutedEventArgs e) => _menu.RefreshAutostart();
}
