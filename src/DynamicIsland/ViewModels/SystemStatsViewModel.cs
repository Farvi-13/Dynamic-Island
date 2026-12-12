using CommunityToolkit.Mvvm.ComponentModel;
using DynamicIsland.Services;

namespace DynamicIsland.ViewModels;

/// <summary>One drive row of the "System" page.</summary>
/// <param name="UsedFraction">Rounded to 0.01, so constant disk writes do not count as a change every tick.</param>
public sealed record DriveItem(string Name, string FreeText, double UsedFraction);

/// <summary>The "System" page. All state changes happen on the UI thread.</summary>
public sealed partial class SystemStatsViewModel : ObservableObject
{
    private readonly ISystemStatsService _stats;
    private readonly IUiDispatcher _ui;
    private bool _isActive;

    public SystemStatsViewModel(ISystemStatsService stats, IUiDispatcher ui)
    {
        _stats = stats;
        _ui = ui;

        CpuText = StatsFormatter.Placeholder;
        MemoryText = StatsFormatter.Placeholder;
        DownloadText = StatsFormatter.Placeholder;
        UploadText = StatsFormatter.Placeholder;
        Drives = [];

        // App-lifetime singleton: never unsubscribes.
        _stats.StatsUpdated += OnStatsUpdated;
        if (_stats.Current is { } current)
            _ui.Post(() => Apply(current));
    }

    /// <summary>
    /// Whether the page is actually visible (island expanded and this page selected).
    /// The service polls only while this is true.
    /// </summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value)
                return;

            _isActive = value;
            _stats.SetPolling(value);
        }
    }

    [ObservableProperty]
    public partial string CpuText { get; private set; }

    [ObservableProperty]
    public partial double CpuFraction { get; private set; }

    [ObservableProperty]
    public partial string MemoryText { get; private set; }

    [ObservableProperty]
    public partial double MemoryFraction { get; private set; }

    [ObservableProperty]
    public partial string DownloadText { get; private set; }

    [ObservableProperty]
    public partial string UploadText { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DriveItem> Drives { get; private set; }

    // Thread pool, under the service lock: only queue work.
    private void OnStatsUpdated(object? sender, SystemStats stats) => _ui.Post(() => Apply(stats));

    private void Apply(SystemStats stats)
    {
        CpuText = stats.CpuUsage is { } cpu ? StatsFormatter.Percent(cpu) : StatsFormatter.Placeholder;
        CpuFraction = stats.CpuUsage ?? 0;

        if (stats.Memory is { } memory)
        {
            MemoryText = StatsFormatter.Memory(memory.UsedBytes, memory.TotalBytes);
            MemoryFraction = memory.TotalBytes == 0 ? 0 : (double)memory.UsedBytes / memory.TotalBytes;
        }
        else
        {
            MemoryText = StatsFormatter.Placeholder;
            MemoryFraction = 0;
        }

        DownloadText = stats.Network is { } down ? StatsFormatter.Rate(down.DownloadBytesPerSecond) : StatsFormatter.Placeholder;
        UploadText = stats.Network is { } up ? StatsFormatter.Rate(up.UploadBytesPerSecond) : StatsFormatter.Placeholder;

        DriveItem[] drives = [.. stats.Drives.Select(d => new DriveItem(
            d.Name,
            $"{StatsFormatter.Size(d.FreeBytes)} вільно",
            d.TotalBytes > 0 ? Math.Round(1 - (double)d.FreeBytes / d.TotalBytes, 2) : 0))];

        // Reassign only on a real change, so the ItemsControl is not rebuilt every second.
        if (!drives.SequenceEqual(Drives))
            Drives = drives;
    }
}
