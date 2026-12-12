namespace DynamicIsland.Services;

/// <summary>
/// Pure computations over two consecutive measurements. No Win32, no clock: designed for unit tests.
/// </summary>
public static class SystemStatsMath
{
    /// <summary>
    /// CPU load (0..1) between two <see cref="CpuTimes"/> samples, or <c>null</c> when no time elapsed
    /// or the counters went backwards.
    /// </summary>
    public static double? ComputeCpuUsage(CpuTimes previous, CpuTimes current)
    {
        if (current.Idle < previous.Idle || current.Kernel < previous.Kernel || current.User < previous.User)
            return null;

        ulong idle = current.Idle - previous.Idle;
        ulong total = (current.Kernel - previous.Kernel) + (current.User - previous.User); // kernel includes idle
        if (total == 0)
            return null;

        double busy = (double)(total - Math.Min(idle, total)) / total;
        return Math.Clamp(busy, 0, 1);
    }

    /// <summary>
    /// Throughput between two counter samples taken <paramref name="elapsed"/> apart. Only interfaces
    /// present in both samples count (an adapter appearing or vanishing causes no spike); a counter that
    /// went backwards (reset) contributes 0. Null when <paramref name="elapsed"/> is not positive.
    /// </summary>
    public static NetworkRate? ComputeNetworkRate(NetworkCounters previous, NetworkCounters current, TimeSpan elapsed)
    {
        if (elapsed <= TimeSpan.Zero)
            return null;

        long received = 0;
        long sent = 0;
        foreach (var (id, now) in current.ByInterface)
        {
            if (!previous.ByInterface.TryGetValue(id, out var before))
                continue;

            received += Math.Max(0, now.Received - before.Received);
            sent += Math.Max(0, now.Sent - before.Sent);
        }

        double seconds = elapsed.TotalSeconds;
        return new NetworkRate(received / seconds, sent / seconds);
    }
}
