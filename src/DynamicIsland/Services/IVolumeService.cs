namespace DynamicIsland.Services;

/// <summary>Master volume of the default output (render) device.</summary>
public interface IVolumeService
{
    /// <summary>Current volume, or <c>null</c> when there is no output device.</summary>
    VolumeInfo? Current { get; }

    /// <summary>
    /// Raised whenever <see cref="Current"/> changes from outside this app (keyboard, Windows flyout,
    /// mixer, default device switch). Changes made through <see cref="SetLevel"/> / <see cref="SetMuted"/>
    /// update <see cref="Current"/> but are not echoed back, so a slider under the mouse never jumps.
    /// </summary>
    /// <remarks>
    /// Raised on background (COM) threads and while holding the service's internal lock, so that
    /// events are delivered in exactly the order the state changed. Handlers must be non-blocking:
    /// do not call the UI thread synchronously, do not wait on tasks and do not call back into the
    /// service. Only queue work (e.g. <c>IUiDispatcher.Post</c>), otherwise a deadlock is possible.
    /// </remarks>
    event EventHandler<VolumeInfo?>? VolumeChanged;

    /// <summary>Sets the scalar volume (0..1). Does nothing when there is no device.</summary>
    void SetLevel(float level);

    /// <summary>Mutes or unmutes the device. Does nothing when there is no device.</summary>
    void SetMuted(bool muted);
}
