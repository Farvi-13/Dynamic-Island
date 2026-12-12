using System.Management;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace DynamicIsland.Services;

/// <summary>
/// Brightness of the built-in display via WMI (<c>root\WMI</c>: <c>WmiMonitorBrightness</c>,
/// <c>WmiMonitorBrightnessMethods</c>, <c>WmiMonitorBrightnessEvent</c>). Knows nothing about WPF.
/// </summary>
/// <remarks>
/// <para>
/// Synchronization: every read and write of the mutable fields, as well as raising
/// <see cref="BrightnessChanged"/>, happens under <see cref="_gate"/> only.
/// </para>
/// <para>
/// WMI calls are never made under <see cref="_gate"/> and never on the UI thread. The event watcher is
/// stopped and released outside the lock: stopping may wait for a callback that is blocked on it.
/// </para>
/// <para>
/// WMI brightness events carry no context, so our own changes cannot be told apart by tag: events
/// are ignored while a send series is running and for <see cref="EchoWindow"/> after the last send;
/// then the actual value is read back once (the driver may round to discrete levels).
/// </para>
/// </remarks>
public sealed class BrightnessService : IBrightnessService, IHostedService
{
    private const string WmiNamespace = @"root\WMI";

    /// <summary>Minimum time between two brightness writes.</summary>
    private static readonly TimeSpan SendInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>How long after our last write incoming events are treated as its echo.</summary>
    private static readonly TimeSpan EchoWindow = TimeSpan.FromMilliseconds(500);

    private readonly ILogger<BrightnessService> _logger;
    private readonly TimeProvider _timeProvider;

    private readonly Lock _gate = new();
    private ManagementEventWatcher? _watcher;
    private Display? _display;
    private BrightnessInfo? _current;
    private long _displayVersion; // only the detection holding the latest version may install its result
    private bool _stopped;

    private int? _pending;              // latest requested level not yet sent
    private bool _sending;              // a send loop is running
    private DateTimeOffset _suppressUntil;
    private long _sendGeneration;       // bumped by every request; a stale read-back is dropped

    public BrightnessService(ILogger<BrightnessService> logger, TimeProvider timeProvider)
    {
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public BrightnessInfo? Current
    {
        get
        {
            lock (_gate)
                return _current;
        }
    }

    public event EventHandler<BrightnessInfo?>? BrightnessChanged;

    public Task StartAsync(CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            try
            {
                var watcher = new ManagementEventWatcher(
                    new ManagementScope(WmiNamespace),
                    new WqlEventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
                watcher.EventArrived += OnBrightnessEvent;

                try
                {
                    watcher.Start();
                }
                catch
                {
                    Release(watcher);
                    throw;
                }

                bool installed;
                lock (_gate)
                {
                    installed = !_stopped;
                    if (installed)
                        _watcher = watcher;
                }

                if (!installed)
                {
                    Release(watcher); // stopped while starting
                    return;
                }

                // Lid closed / reopened, monitors (dis)connected: the built-in display may come and go.
                SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
                bool stopped;
                lock (_gate)
                    stopped = _stopped;
                if (stopped)
                {
                    SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                    return;
                }

                DetectDisplay();
            }
            catch (ManagementException ex)
            {
                // Expected on desktops: the WMI brightness classes are "not supported" without a built-in panel.
                _logger.LogInformation("WMI brightness is unavailable ({Error}); brightness control is disabled", ex.Message);
            }
            catch (Exception ex)
            {
                // A broken WMI must not prevent the island from starting: the brightness column stays hidden.
                _logger.LogWarning(ex, "WMI is unavailable; brightness control is disabled");
            }
        }, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken)
    {
        ManagementEventWatcher? watcher;
        lock (_gate)
        {
            if (_stopped)
                return Task.CompletedTask;

            _stopped = true;
            _displayVersion++;  // in-flight detections must not install a display after stop
            _sendGeneration++;  // nor may a pending read-back publish
            _pending = null;

            watcher = _watcher;
            _watcher = null;
        }

        // Outside the lock (see remarks).
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        Release(watcher);
        return Task.CompletedTask;
    }

    public void SetLevel(int level)
    {
        level = Math.Clamp(level, 0, 100);
        lock (_gate)
        {
            if (_stopped || _display is null || _current is null)
                return;

            _current = new BrightnessInfo(level); // silently: the caller already knows the new value
            _pending = level;
            _sendGeneration++;

            if (_sending)
                return; // the running loop picks the new value up

            _sending = true;
        }

        _ = Task.Run(SendLoopAsync);
    }

    /// <summary>
    /// Sends the latest pending value at most once per <see cref="SendInterval"/> until nothing is
    /// pending, then reads the actual value back once. Never throws.
    /// </summary>
    private async Task SendLoopAsync()
    {
        try
        {
            long generation;
            while (true)
            {
                int value;
                Display display;
                lock (_gate)
                {
                    if (_stopped || _pending is null || _display is null)
                    {
                        _pending = null;
                        _sending = false;
                        generation = _sendGeneration;
                        break;
                    }

                    value = _pending.Value;
                    _pending = null;
                    display = _display;
                    _suppressUntil = _timeProvider.GetUtcNow() + EchoWindow;
                }

                Send(display, value);
                await Task.Delay(SendInterval, _timeProvider).ConfigureAwait(false);
            }

            await Task.Delay(EchoWindow, _timeProvider).ConfigureAwait(false);
            ReadBack(generation);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Brightness send loop failed");
            lock (_gate)
                _sending = false;
        }
    }

    private void Send(Display display, int value)
    {
        try
        {
            using var methods = new ManagementObject(display.MethodsPath);
            using var args = methods.GetMethodParameters("WmiSetBrightness");
            args["Timeout"] = 1u;
            args["Brightness"] = (byte)value;
            using var result = methods.InvokeMethod("WmiSetBrightness", args, null);
        }
        catch (ManagementException ex)
        {
            // Typically the display went away (lid closed); find out what is there now.
            _logger.LogDebug(ex, "Setting brightness failed");
            _ = Task.Run(DetectDisplay);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Setting brightness failed");
        }
    }

    /// <summary>Publishes the actual brightness after a send series, unless a newer request came in.</summary>
    private void ReadBack(long generation)
    {
        long displayVersion;
        lock (_gate)
        {
            if (_stopped || _sending || generation != _sendGeneration || _display is null)
                return;

            displayVersion = _displayVersion;
        }

        DisplayReading? reading = QueryDisplay();

        lock (_gate)
        {
            if (_stopped || _sending || generation != _sendGeneration || displayVersion != _displayVersion)
                return;

            // A different (or no) display is handled by the next detection.
            if (reading is null || _display is null || !SameInstance(reading.Display.InstanceName, _display.InstanceName))
                return;

            PublishLocked(new BrightnessInfo(reading.Level));
        }
    }

    /// <summary>Finds the built-in display and publishes its brightness. Fire-and-forget safe: never throws.</summary>
    private void DetectDisplay()
    {
        long version;
        lock (_gate)
        {
            if (_stopped)
                return;

            version = ++_displayVersion;
        }

        DisplayReading? reading = QueryDisplay();

        lock (_gate)
        {
            if (_stopped || version != _displayVersion)
                return; // a newer detection or stop happened meanwhile

            if (reading is null)
            {
                _display = null;
                _pending = null;
                PublishLocked(null);
                return;
            }

            bool sameDisplay = _display is not null && SameInstance(_display.InstanceName, reading.Display.InstanceName);
            _display = reading.Display;

            // Do not yank the slider while the user is dragging it; the read-back after the series fixes it.
            if (sameDisplay && (_sending || _timeProvider.GetUtcNow() < _suppressUntil))
                return;

            PublishLocked(new BrightnessInfo(reading.Level));
        }
    }

    /// <summary>
    /// Reads the first active built-in display and its brightness. Null when there is none
    /// (desktops report "not supported") or WMI fails.
    /// </summary>
    private DisplayReading? QueryDisplay()
    {
        try
        {
            string? instance = null;
            int level = 0;
            using (var searcher = new ManagementObjectSearcher(
                       WmiNamespace, "SELECT InstanceName, CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE"))
            using (var results = searcher.Get())
            {
                foreach (ManagementBaseObject item in results)
                {
                    using (item)
                    {
                        if (instance is null && item["InstanceName"] is string name)
                        {
                            instance = name;
                            level = Math.Clamp(Convert.ToInt32(item["CurrentBrightness"]), 0, 100);
                        }
                    }
                }
            }

            if (instance is null)
                return null;

            // The methods object's path is kept as is, so the instance name never has to be escaped.
            string? methodsPath = null;
            using (var searcher = new ManagementObjectSearcher(WmiNamespace, "SELECT * FROM WmiMonitorBrightnessMethods"))
            using (var results = searcher.Get())
            {
                foreach (ManagementBaseObject item in results)
                {
                    using (item)
                    {
                        if (methodsPath is null
                            && item is ManagementObject methods
                            && item["InstanceName"] is string name
                            && SameInstance(name, instance))
                        {
                            methodsPath = methods.Path.Path;
                        }
                    }
                }
            }

            return methodsPath is null ? null : new DisplayReading(new Display(instance, methodsPath), level);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No controllable built-in display");
            return null;
        }
    }

    // WMI thread.
    private void OnBrightnessEvent(object sender, EventArrivedEventArgs e)
    {
        string? instance;
        int level;
        try
        {
            instance = e.NewEvent["InstanceName"] as string;
            level = Math.Clamp(Convert.ToInt32(e.NewEvent["Brightness"]), 0, 100);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Malformed brightness event");
            return;
        }

        lock (_gate)
        {
            if (_stopped || _display is null || instance is null || !SameInstance(instance, _display.InstanceName))
                return;

            // Most likely the echo of our own change (see remarks).
            if (_sending || _timeProvider.GetUtcNow() < _suppressUntil)
                return;

            PublishLocked(new BrightnessInfo(level));
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => _ = Task.Run(DetectDisplay);

    private void Release(ManagementEventWatcher? watcher)
    {
        if (watcher is null)
            return;

        watcher.EventArrived -= OnBrightnessEvent;
        try
        {
            watcher.Stop();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to stop the brightness event watcher");
        }

        try
        {
            watcher.Dispose();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to dispose the brightness event watcher");
        }
    }

    private void PublishLocked(BrightnessInfo? info)
    {
        if (Equals(_current, info))
            return;

        _current = info;
        BrightnessChanged?.Invoke(this, info);
    }

    private static bool SameInstance(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private sealed record Display(string InstanceName, string MethodsPath);

    private sealed record DisplayReading(Display Display, int Level);
}
