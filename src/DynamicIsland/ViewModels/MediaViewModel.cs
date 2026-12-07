using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicIsland.Services;
using Microsoft.Extensions.Logging;

namespace DynamicIsland.ViewModels;

/// <summary>"Now playing" part of the island. All state changes happen on the UI thread.</summary>
public sealed partial class MediaViewModel : ObservableObject
{
    // Enough for a 72 DIP cover at 200% scale without keeping a full-size bitmap in memory.
    private const int ThumbnailDecodeWidth = 160;

    private readonly IMediaService _media;
    private readonly IUiDispatcher _ui;
    private readonly ILogger<MediaViewModel> _logger;
    private byte[]? _lastThumbnailBytes;

    public MediaViewModel(IMediaService media, IUiDispatcher ui, ILogger<MediaViewModel> logger)
    {
        _media = media;
        _ui = ui;
        _logger = logger;

        // Subscribe first, then queue the current value (read now, not when the item runs).
        // Current and the event are synchronized by the same lock in the service and both go
        // through one FIFO dispatcher queue, so an older state can never be applied after a newer one.
        // App-lifetime singleton: never unsubscribes.
        _media.MediaChanged += OnMediaChanged;
        var current = _media.Current;
        _ui.Post(() => Apply(current));
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayPauseCommand), nameof(NextCommand), nameof(PreviousCommand))]
    public partial bool HasMedia { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Artist { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsPlaying { get; private set; }

    [ObservableProperty]
    public partial ImageSource? Thumbnail { get; private set; }

    // AsyncRelayCommand does not run again while the previous execution is in progress (no double-send).
    // The play/pause icon is not toggled optimistically: it follows PlaybackInfoChanged from the player.
    [RelayCommand(CanExecute = nameof(HasMedia))]
    private Task PlayPauseAsync() => _media.PlayPauseAsync();

    [RelayCommand(CanExecute = nameof(HasMedia))]
    private Task NextAsync() => _media.NextAsync();

    [RelayCommand(CanExecute = nameof(HasMedia))]
    private Task PreviousAsync() => _media.PreviousAsync();

    // Background thread, under the service lock: only queue work.
    private void OnMediaChanged(object? sender, MediaInfo? info) => _ui.Post(() => Apply(info));

    private void Apply(MediaInfo? info)
    {
        HasMedia = info is not null;
        Title = info?.Title ?? string.Empty;
        Artist = info?.Artist ?? string.Empty;
        IsPlaying = info?.IsPlaying ?? false;

        var bytes = info?.Thumbnail;
        if (ReferenceEquals(bytes, _lastThumbnailBytes))
            return; // same picture (see MediaInfo.Thumbnail contract)

        _lastThumbnailBytes = bytes;
        Thumbnail = bytes is null ? null : Decode(bytes);
    }

    private ImageSource? Decode(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // read fully now, so the stream can be disposed
            image.DecodePixelWidth = ThumbnailDecodeWidth;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to decode media thumbnail");
            return null; // placeholder is shown
        }
    }
}
