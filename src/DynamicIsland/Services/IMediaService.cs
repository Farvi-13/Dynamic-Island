namespace DynamicIsland.Services;

/// <summary>System-wide "now playing" information and transport controls.</summary>
public interface IMediaService
{
    /// <summary>What is playing now, or <c>null</c> when nothing is.</summary>
    MediaInfo? Current { get; }

    /// <summary>Raised whenever <see cref="Current"/> changes; the argument is the new value.</summary>
    /// <remarks>
    /// Raised on background (WinRT) threads and while holding the service's internal lock, so that
    /// events are delivered in exactly the order the state changed. Handlers must be non-blocking:
    /// do not call the UI thread synchronously (e.g. <c>Dispatcher.Invoke</c>), do not wait on tasks
    /// and do not call back into the service. Only queue work (e.g. <c>IUiDispatcher.Post</c>),
    /// otherwise a deadlock is possible.
    /// </remarks>
    event EventHandler<MediaInfo?>? MediaChanged;

    Task PlayPauseAsync();

    Task NextAsync();

    Task PreviousAsync();
}
