namespace DynamicIsland.Services;

public interface IDisplayService
{
    /// <summary>
    /// Moves the window to the top-center of the primary monitor's work area.
    /// Works in physical pixels and does not change the window size (WPF owns it).
    /// </summary>
    void PositionAtTopCenterOfPrimary(nint hwnd);
}
