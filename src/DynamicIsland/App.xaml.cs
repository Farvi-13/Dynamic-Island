using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using DynamicIsland.Services;
using DynamicIsland.ViewModels;
using DynamicIsland.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DynamicIsland;

public partial class App : Application
{
    private IHost? _host;
    private ILogger<App>? _logger;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Global handlers go first, before any work that could throw.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            var builder = Host.CreateApplicationBuilder(e.Args);

            builder.Services.Configure<IslandOptions>(_ => { });
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
            builder.Services.AddSingleton<IAppLifetime, AppLifetime>();
            builder.Services.AddSingleton<IDisplayService, DisplayService>();
            builder.Services.AddSingleton<ICursorEdgeService, CursorEdgeService>();

            // One instance serves both as IMediaService and as the hosted service.
            builder.Services.AddSingleton<MediaService>();
            builder.Services.AddSingleton<IMediaService>(sp => sp.GetRequiredService<MediaService>());
            builder.Services.AddHostedService(sp => sp.GetRequiredService<MediaService>());

            builder.Services.AddSingleton<VolumeService>();
            builder.Services.AddSingleton<IVolumeService>(sp => sp.GetRequiredService<VolumeService>());
            builder.Services.AddHostedService(sp => sp.GetRequiredService<VolumeService>());

            builder.Services.AddSingleton<BrightnessService>();
            builder.Services.AddSingleton<IBrightnessService>(sp => sp.GetRequiredService<BrightnessService>());
            builder.Services.AddHostedService(sp => sp.GetRequiredService<BrightnessService>());

            builder.Services.AddSingleton<SystemStatsService>();
            builder.Services.AddSingleton<ISystemStatsService>(sp => sp.GetRequiredService<SystemStatsService>());
            builder.Services.AddHostedService(sp => sp.GetRequiredService<SystemStatsService>());

            builder.Services.AddSingleton<MediaViewModel>();
            builder.Services.AddSingleton<SystemStatsViewModel>();
            builder.Services.AddSingleton<VolumeViewModel>();
            builder.Services.AddSingleton<BrightnessViewModel>();
            builder.Services.AddSingleton<IslandViewModel>();
            builder.Services.AddSingleton<IslandWindow>();

            _host = builder.Build();
            _logger = _host.Services.GetRequiredService<ILogger<App>>();

            await _host.StartAsync();

            _host.Services.GetRequiredService<IslandWindow>().Show();

            // We are on the UI thread here, so the polling DispatcherTimer binds to it.
            _host.Services.GetRequiredService<ICursorEdgeService>().Start();

            // Resumes when IAppLifetime.Shutdown() -> StopApplication() is called;
            // WaitForShutdownAsync stops all hosted services itself.
            await _host.WaitForShutdownAsync();
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Log(ex, "Startup failed");
            MessageBox.Show(
                $"Не вдалося запустити Dynamic Island:\n{ex.Message}",
                "Dynamic Island",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            // With ShutdownMode=OnExplicitShutdown the process would otherwise stay alive.
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception, "Unhandled UI exception");
        // A single failing UI handler must not take the island down.
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        // Non-UI thread: the process terminates anyway, we can only log.
        if (e.ExceptionObject is Exception ex)
            Log(ex, "Unhandled exception (terminating: {Terminating})", e.IsTerminating);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Log(e.Exception, "Unobserved task exception");
        e.SetObserved();
    }

    private void Log(Exception ex, string message, params object?[] args)
    {
        if (_logger is not null)
            _logger.LogError(ex, message, args);
        else
            Debug.WriteLine($"{message}: {ex}");
    }
}
