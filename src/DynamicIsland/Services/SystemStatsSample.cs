namespace DynamicIsland.Services;

/// <summary>Cumulative system times (100 ns units), as returned by <c>GetSystemTimes</c>. Kernel includes idle.</summary>
public readonly record struct CpuTimes(ulong Idle, ulong Kernel, ulong User);

/// <summary>Cumulative byte counters per network interface, keyed by interface id.</summary>
public sealed record NetworkCounters(IReadOnlyDictionary<string, (long Received, long Sent)> ByInterface);
