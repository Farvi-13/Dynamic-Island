using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using DynamicIsland.Services;
using DynamicIsland.ViewModels;
using Microsoft.Win32;
using static DynamicIsland.Interop.NativeMethods;

namespace DynamicIsland.Views;

/// <summary>
/// Thin code-behind: Win32 glue (extended styles, no-activate, positioning)
/// and forwarding of mouse/menu state to the view model.
/// </summary>
public partial class IslandWindow : Window
{
    private readonly IslandViewModel _viewModel;
    private readonly IDisplayService _displayService;
    private nint _hwnd;

    public IslandWindow(IslandViewModel viewModel, IDisplayService displayService)
    {
        _viewModel = viewModel;
        _displayService = displayService;
        InitializeComponent();
        DataContext = viewModel;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;

        // Not in Alt+Tab, never activated (does not steal focus).
        var exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);

        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        Reposition();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        // Run after WPF has applied the new physical size, then re-center from the real rect.
        Dispatcher.BeginInvoke(Reposition, DispatcherPriority.Loaded);
    }

    protected override void OnClosed(EventArgs e)
    {
        // Static event: unsubscribe to avoid a leak.
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        base.OnClosed(e);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        // Raised on a non-UI thread.
        Dispatcher.BeginInvoke(Reposition, DispatcherPriority.Loaded);

    private void Reposition() => _displayService.PositionAtTopCenterOfPrimary(_hwnd);

    private static nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return MA_NOACTIVATE;
        }
        return 0;
    }

    private void Pill_MouseEnter(object sender, MouseEventArgs e) => _viewModel.IsHovered = true;

    private void Pill_MouseLeave(object sender, MouseEventArgs e) => _viewModel.IsHovered = false;

    private void ContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        _viewModel.Menu.RefreshAutostart(); // the registry may have changed (e.g. Task Manager)
        _viewModel.IsMenuOpen = true;
    }

    private void ContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        // The menu captures the mouse, so MouseLeave may have fired while it was open:
        // resync with the real pointer state.
        _viewModel.IsHovered = Pill.IsMouseOver;
        _viewModel.IsMenuOpen = false;
    }
}
