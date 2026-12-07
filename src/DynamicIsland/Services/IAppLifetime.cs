namespace DynamicIsland.Services;

/// <summary>
/// Application lifetime control, abstracted so view models do not depend on
/// <see cref="System.Windows.Application"/> and can be unit-tested.
/// </summary>
public interface IAppLifetime
{
    /// <summary>Requests a graceful shutdown: hosted services stop, then the app exits.</summary>
    void Shutdown();
}
