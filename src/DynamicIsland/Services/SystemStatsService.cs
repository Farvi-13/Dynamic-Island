using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static DynamicIsland.Interop.NativeMethods;

namespace DynamicIsland.Services;

/// <summary>
/// System load via <c>GetSystemTimes</c>, <c>GlobalMemoryStatusEx</c>, <see cref="NetworkInterface"/> and
/// <see cref="DriveInfo"/> (no PerformanceCounter). Knows nothing about WPF.
/// </summary>
/// <remarks>
/// <para>
/// Synchronization: every read and write of the mutable fields, as well as raising
/// <see cref="StatsUpdated"/>, happens under <see cref="_gate"/> only. Measuring happens outside it.
/// </para>
/// <para>
/// Polling uses a one-shot <see cref="ITimer"/> that is re-armed after each measurement, so slow
/// measurements (e.g. a spinning-up disk) never overlap. Each enable bumps <see cref="_pollVersion"/>;
/// ticks of an older version are dropped. The baseline is discarded on disable, so the first CPU value
/// after a pause is not an average over the whole pause.
/// </para>
/// </remarks>
public sealed class SystemStatsService : ISystemStatsService, IHostedService
{
    /// <summary>Delay between the baseline measurement and the first published snapshot.</summary>
    private static readonly TimeSpan FirstSampleDelay = TimeSpan.FromMilliseconds(300);

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly ILogger<SystemStatsService> _logger;
    private readonly TimeProvider _timeProvider;

    private readonly Lock _gate = new();
    private ITimer? _timer;
    private bool _polling;
    private bool _stopped;
    private long _pollVersion;
    private Sample? _previous;
    private SystemStats? _current;

    public SystemStatsService(ILogger<SystemStatsService> logger, TimeProvider timeProvider)
    {
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public SystemStats? Current
    {
        get
        {
            lock (_gate)
                return _current;
        }
    }

    public event EventHandler<SystemStats>? StatsUpdated;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask; // polling is on demand

    public Task StopAsync(CancellationToken cancellationToken)
    {
        ITimer? timer;
        lock (_gate)
        {
            _stopped = true;
            timer = StopPollingLocked();
        }

        timer?.Dispose(); // outside the lock, like every release in the services
        return Task.CompletedTask;
    }

    public void SetPolling(bool enabled)
    {
        ITimer? old = null;
        lock (_gate)
        {
            if (_stopped || enabled == _polling)
                return;

            if (enabled)
            {
                _polling = true;
                _previous = null;
                long version = ++_pollVersion;
                // Fires on the pool right away; the callback blocks on _gate until _timer is assigned.
                _timer = _timeProvider.CreateTimer(OnTick, version, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
            }
            else
            {
                old = StopPollingLocked();
            }
        }

        old?.Dispose();
    }

    private ITimer? StopPollingLocked()
    {
        _polling = false;
        _pollVersion++;  // a tick that is measuring right now will be dropped
        _previous = null;

        var timer = _timer;
        _timer = null;
        return timer;
    }

    // Thread pool. Must never throw: an exception in a timer callback would crash the process.
    private void OnTick(object? state)
    {
        try
        {
            long version = (long)state!;
            lock (_gate)
            {
                if (!_polling || version != _pollVersion)
                    return;
            }

            Sample sample = TakeSample();

            lock (_gate)
            {
                if (_stopped || !_polling || version != _pollVersion)
                    return;

                Sample? previous = _previous;
                _previous = sample;

                if (previous is not null)
                {
                    var stats = Compute(previous, sample);
                    _current = stats;
                    StatsUpdated?.Invoke(this, stats);
                }

                _timer?.Change(previous is null ? FirstSampleDelay : Interval, Timeout.InfiniteTimeSpan);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "System stats tick failed");
        }
    }

    private SystemStats Compute(Sample previous, Sample current)
    {
        double? cpu = previous.Cpu is { } before && current.Cpu is { } now
            ? SystemStatsMath.ComputeCpuUsage(before, now)
            : null;

        NetworkRate? network = previous.Network is not null && current.Network is not null
            ? SystemStatsMath.ComputeNetworkRate(
                previous.Network, current.Network, _timeProvider.GetElapsedTime(previous.Timestamp, current.Timestamp))
            : null;

        return new SystemStats(cpu, current.Memory, network, current.Drives);
    }

    private Sample TakeSample()
    {
        CpuTimes? cpu = ReadCpu();
        NetworkCounters? network = ReadNetwork();
        long timestamp = _timeProvider.GetTimestamp(); // right after the counters the rate depends on
        return new Sample(cpu, network, timestamp, ReadMemory(), ReadDrives());
    }

    private CpuTimes? ReadCpu()
    {
        try
        {
            return GetSystemTimes(out long idle, out long kernel, out long user)
                ? new CpuTimes((ulong)idle, (ulong)kernel, (ulong)user)
                : null;
        }
        catch (Exception ex)
        {
            _logger.LogTrace(ex, "GetSystemTimes failed");
            return null;
        }
    }

    private MemoryUsage? ReadMemory()
    {
        try
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Unsafe.SizeOf<MEMORYSTATUSEX>() };
            return GlobalMemoryStatusEx(ref status)
                ? new MemoryUsage(status.ullTotalPhys, status.ullAvailPhys)
                : null;
        }
        catch (Exception ex)
        {
            _logger.LogTrace(ex, "GlobalMemoryStatusEx failed");
            return null;
        }
    }

    private NetworkCounters? ReadNetwork()
    {
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (Exception ex)
        {
            _logger.LogTrace(ex, "Enumerating network interfaces failed");
            return null;
        }

        var counters = new Dictionary<string, (long Received, long Sent)>(StringComparer.Ordinal);
        foreach (var nic in interfaces)
        {
            // Each adapter on its own: one vanishing mid-measurement must not drop the rest.
            try
            {
                if (nic.OperationalStatus != OperationalStatus.Up
                    || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var statistics = nic.GetIPStatistics();
                counters[nic.Id] = (statistics.BytesReceived, statistics.BytesSent);
            }
            catch (Exception ex)
            {
                _logger.LogTrace(ex, "Reading network interface statistics failed");
            }
        }

        return new NetworkCounters(counters);
    }

    private List<DriveUsage> ReadDrives()
    {
        var result = new List<DriveUsage>();
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (Exception ex)
        {
            _logger.LogTrace(ex, "Enumerating drives failed");
            return result;
        }

        foreach (var drive in drives)
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                    continue;

                result.Add(new DriveUsage(
                    drive.Name.TrimEnd(Path.DirectorySeparatorChar), drive.TotalSize, drive.AvailableFreeSpace));
            }
            catch (Exception ex)
            {
                _logger.LogTrace(ex, "Reading drive {Drive} failed", drive.Name);
            }
        }

        return result;
    }

    /// <summary>One raw measurement; <see cref="Timestamp"/> comes from <see cref="TimeProvider.GetTimestamp"/>.</summary>
    private sealed record Sample(
        CpuTimes? Cpu,
        NetworkCounters? Network,
        long Timestamp,
        MemoryUsage? Memory,
        IReadOnlyList<DriveUsage> Drives);
}
