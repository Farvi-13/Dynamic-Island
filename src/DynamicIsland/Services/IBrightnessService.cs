namespace DynamicIsland.Services;

/// <summary>Brightness of the built-in (laptop) display. External monitors are not supported.</summary>
public interface IBrightnessService
{
    /// <summary>Current brightness, or <c>null</c> when there is no controllable built-in display.</summary>
    BrightnessInfo? Current { get; }

    /// <summary>
    /// Raised whenever <see cref="Current"/> changes from outside this app (brightness keys, Windows
    /// quick settings, adaptive brightness, display appearing or disappearing). Changes made through
    /// <see cref="SetLevel"/> update <see cref="Current"/> but are not echoed back, so a slider under
    /// the mouse never jumps. After a series of own changes the actual value is read back once and
    /// published if the driver rounded it to a different level.
    /// </summary>
    /// <remarks>
    /// Raised on background (WMI) threads and while holding the service's internal lock, so that
    /// events are delivered in exactly the order the state changed. Handlers must be non-blocking:
    /// do not call the UI thread synchronously, do not wait on tasks and do not call back into the
    /// service. Only queue work (e.g. <c>IUiDispatcher.Post</c>), otherwise a deadlock is possible.
    /// </remarks>
    event EventHandler<BrightnessInfo?>? BrightnessChanged;

    /// <summary>
    /// Requests a brightness in percent (0..100). Returns immediately; values are sent to the display
    /// at a limited rate (latest value wins, the final one is always applied). Does nothing when
    /// there is no display.
    /// </summary>
    void SetLevel(int level);
}
