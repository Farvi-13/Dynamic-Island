namespace DynamicIsland.Services;

/// <summary>
/// Marshals work to the UI thread. Abstracted so view models can be tested
/// with an implementation that runs the action immediately.
/// </summary>
public interface IUiDispatcher
{
    /// <summary>Queues <paramref name="action"/> on the UI thread. Safe to call from any thread.</summary>
    void Post(Action action);
}
