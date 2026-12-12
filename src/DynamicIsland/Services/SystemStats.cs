namespace DynamicIsland.Services;

/// <summary>One published snapshot of system load. A field is <c>null</c> when its source is unavailable.</summary>
/// <param name="CpuUsage">Total CPU load, 0..1, averaged over the last interval.</param>
/// <param name="Memory">Physical memory.</param>
/// <param name="Network">Throughput summed over active non-loopback, non-tunnel interfaces.</param>
/// <param name="Drives">Ready fixed drives.</param>
public sealed record SystemStats(
    double? CpuUsage,
    MemoryUsage? Memory,
    NetworkRate? Network,
    IReadOnlyList<DriveUsage> Drives);

/// <summary>Physical memory in bytes.</summary>
public sealed record MemoryUsage(ulong TotalBytes, ulong AvailableBytes)
{
    public ulong UsedBytes => TotalBytes > AvailableBytes ? TotalBytes - AvailableBytes : 0;
}

/// <summary>Network throughput in bytes per second.</summary>
public sealed record NetworkRate(double DownloadBytesPerSecond, double UploadBytesPerSecond);

/// <summary>A fixed drive; <see cref="FreeBytes"/> is the space available to the current user.</summary>
public sealed record DriveUsage(string Name, long TotalBytes, long FreeBytes);
