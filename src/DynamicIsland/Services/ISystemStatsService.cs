namespace DynamicIsland.Services;

/// <summary>Periodic system load snapshots (CPU, memory, network, fixed drives), polled only on demand.</summary>
public interface ISystemStatsService
{
    /// <summary>The latest snapshot, or <c>null</c> before the first one.</summary>
    SystemStats? Current { get; }

    /// <summary>
    /// Raised with every new snapshot while polling is enabled (about once a second).
    /// </summary>
    /// <remarks>
    /// Raised on a thread-pool thread while holding the service's internal lock. Handlers must be
    /// non-blocking and must not call back into the service: only queue work (e.g. <c>IUiDispatcher.Post</c>).
    /// </remarks>
    event EventHandler<SystemStats>? StatsUpdated;

    /// <summary>
    /// Starts or stops polling. Nothing is measured while disabled. After enabling, the first snapshot
    /// arrives shortly (CPU and network rates need two measurements), then about once a second.
    /// </summary>
    void SetPolling(bool enabled);
}
