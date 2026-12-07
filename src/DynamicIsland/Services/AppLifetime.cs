using Microsoft.Extensions.Hosting;

namespace DynamicIsland.Services;

/// <summary>
/// Routes shutdown through the generic host. <see cref="App"/> awaits
/// <c>WaitForShutdownAsync</c>, which stops the services and then closes WPF.
/// </summary>
public sealed class AppLifetime(IHostApplicationLifetime hostLifetime) : IAppLifetime
{
    public void Shutdown() => hostLifetime.StopApplication();
}
