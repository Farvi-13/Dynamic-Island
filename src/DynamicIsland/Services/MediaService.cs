using System.IO;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace DynamicIsland.Services;

/// <summary>
/// "Now playing" via Global System Media Transport Controls (GSMTC). Knows nothing about WPF.
/// </summary>
/// <remarks>
/// Synchronization: every read and write of <see cref="_manager"/>, <see cref="_session"/>,
/// <see cref="_current"/>, <see cref="_refreshVersion"/> and <see cref="_stopped"/>, as well as raising
/// <see cref="MediaChanged"/>, happens under <see cref="_gate"/> only.
/// </remarks>
public sealed class MediaService(ILogger<MediaService> logger) : IMediaService, IHostedService
{
    private const ulong MaxThumbnailBytes = 5 * 1024 * 1024;

    private readonly Lock _gate = new();
    private SessionManager? _manager;
    private Session? _session;
    private MediaInfo? _current;
    private long _refreshVersion; // only the refresh holding the latest version may publish
    private bool _stopped;

    public MediaInfo? Current
    {
        get
        {
            lock (_gate)
                return _current;
        }
    }

    public event EventHandler<MediaInfo?>? MediaChanged;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var manager = await SessionManager.RequestAsync().AsTask(cancellationToken).ConfigureAwait(false);

            bool refresh;
            lock (_gate)
            {
                if (_stopped)
                    return;

                _manager = manager;
                manager.CurrentSessionChanged += OnCurrentSessionChanged;
                refresh = SwitchSessionLocked(manager.GetCurrentSession());
            }

            if (refresh)
                _ = RefreshAsync();
        }
        catch (Exception ex)
        {
            // A broken media API must not prevent the island from starting: stay in the empty state.
            logger.LogWarning(ex, "Media session manager is unavailable; media info is disabled");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_stopped)
                return Task.CompletedTask;

            _stopped = true;
            _refreshVersion++; // in-flight refreshes must not publish after stop

            if (_manager is not null)
                _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            DetachSessionLocked();
            _manager = null;
        }

        return Task.CompletedTask;
    }

    public Task PlayPauseAsync() => SendCommandAsync(static s => s.TryTogglePlayPauseAsync(), "play/pause");

    public Task NextAsync() => SendCommandAsync(static s => s.TrySkipNextAsync(), "next");

    public Task PreviousAsync() => SendCommandAsync(static s => s.TrySkipPreviousAsync(), "previous");

    private void OnCurrentSessionChanged(SessionManager sender, CurrentSessionChangedEventArgs args)
    {
        bool refresh;
        lock (_gate)
        {
            if (_stopped || _manager is null)
                return;

            refresh = SwitchSessionLocked(_manager.GetCurrentSession());
        }

        if (refresh)
            _ = RefreshAsync();
    }

    // May fire several times in a row (e.g. title first, cover later). Each call starts a refresh;
    // the version check in RefreshAsync lets only the latest one publish.
    // Always refreshes the *current* session, so a late event from a detached session is harmless.
    private void OnMediaPropertiesChanged(Session sender, MediaPropertiesChangedEventArgs args) => _ = RefreshAsync();

    private void OnPlaybackInfoChanged(Session sender, PlaybackInfoChangedEventArgs args)
    {
        try
        {
            lock (_gate)
            {
                if (_stopped || _session is null || _current is null)
                    return;

                bool isPlaying = IsPlaying(_session);
                if (isPlaying != _current.IsPlaying)
                    PublishLocked(_current with { IsPlaying = isPlaying }); // same Thumbnail array → no re-decode
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Failed to read playback info");
        }
    }

    /// <summary>Re-subscribes to <paramref name="newSession"/>. Returns true if a refresh should follow.</summary>
    private bool SwitchSessionLocked(Session? newSession)
    {
        DetachSessionLocked();

        _session = newSession;
        _refreshVersion++; // results that belong to the old session are now stale

        if (newSession is null)
        {
            PublishLocked(null); // player closed / nothing playing → empty state
            return false;
        }

        newSession.MediaPropertiesChanged += OnMediaPropertiesChanged;
        newSession.PlaybackInfoChanged += OnPlaybackInfoChanged;
        return true;
    }

    private void DetachSessionLocked()
    {
        if (_session is null)
            return;

        _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
        _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
        _session = null;
    }

    /// <summary>Fire-and-forget safe: never throws.</summary>
    private async Task RefreshAsync()
    {
        long version;
        Session session;
        lock (_gate)
        {
            if (_stopped || _session is null)
                return;

            version = ++_refreshVersion;
            session = _session;
        }

        try
        {
            var properties = await session.TryGetMediaPropertiesAsync().AsTask().ConfigureAwait(false);
            var thumbnail = await ReadThumbnailAsync(properties?.Thumbnail).ConfigureAwait(false);

            lock (_gate)
            {
                // A newer refresh or a session switch happened while we were loading: drop this result.
                if (_stopped || version != _refreshVersion)
                    return;

                if (properties is null || string.IsNullOrWhiteSpace(properties.Title))
                {
                    PublishLocked(null);
                    return;
                }

                // Same picture as before → keep the old array so consumers can skip decoding.
                if (thumbnail is not null && _current?.Thumbnail is { } previous && previous.AsSpan().SequenceEqual(thumbnail))
                    thumbnail = previous;

                // Read playback state at publish time, so a slow cover load cannot resurrect a stale play/pause state.
                PublishLocked(new MediaInfo(properties.Title, properties.Artist ?? string.Empty, thumbnail, IsPlaying(session)));
            }
        }
        catch (Exception ex)
        {
            // Typically the session went away mid-request; the next CurrentSessionChanged fixes the state.
            logger.LogDebug(ex, "Failed to refresh media properties");
        }
    }

    private async Task<byte[]?> ReadThumbnailAsync(IRandomAccessStreamReference? reference)
    {
        if (reference is null)
            return null;

        try
        {
            using var stream = await reference.OpenReadAsync().AsTask().ConfigureAwait(false);
            if (stream.Size == 0 || stream.Size > MaxThumbnailBytes)
                return null;

            using var input = stream.AsStreamForRead();
            using var buffer = new MemoryStream((int)stream.Size);
            await input.CopyToAsync(buffer).ConfigureAwait(false);
            return buffer.ToArray();
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Failed to read media thumbnail");
            return null; // UI shows the placeholder
        }
    }

    private async Task SendCommandAsync(Func<Session, IAsyncOperation<bool>> command, string name)
    {
        Session? session;
        lock (_gate)
            session = _stopped ? null : _session;

        if (session is null)
            return;

        try
        {
            await command(session).AsTask().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The session may have closed between the click and the call.
            logger.LogDebug(ex, "Media command '{Command}' failed", name);
        }
    }

    private static bool IsPlaying(Session session) =>
        session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

    private void PublishLocked(MediaInfo? info)
    {
        if (ReferenceEquals(_current, info))
            return;

        _current = info;
        MediaChanged?.Invoke(this, info);
    }
}
