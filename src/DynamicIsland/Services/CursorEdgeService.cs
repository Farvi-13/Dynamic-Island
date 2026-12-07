using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Extensions.Options;
using static DynamicIsland.Interop.NativeMethods;

namespace DynamicIsland.Services;

/// <summary>
/// Polls the cursor position with a <see cref="DispatcherTimer"/>. The timer ticks on the
/// UI thread, so <see cref="TriggerZoneChanged"/> is raised there and needs no marshalling.
/// </summary>
public sealed class CursorEdgeService(IOptions<IslandOptions> options) : ICursorEdgeService, IDisposable
{
    private readonly IslandOptions _options = options.Value;
    private DispatcherTimer? _timer;

    public bool IsInTriggerZone { get; private set; }

    public event EventHandler? TriggerZoneChanged;

    public void Start()
    {
        if (_timer is not null)
            return;

        // Binds to the calling thread's dispatcher, hence "call on the UI thread".
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = _options.CursorPollInterval };
        _timer.Tick += OnTick;
        _timer.Start();
    }

    public void Dispose()
    {
        if (_timer is null)
            return;

        _timer.Stop();
        _timer.Tick -= OnTick;
        _timer = null;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        bool inZone = IsCursorInZone();
        if (inZone == IsInTriggerZone)
            return;

        IsInTriggerZone = inZone;
        TriggerZoneChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool IsCursorInZone()
    {
        // Per-monitor V2 process: physical pixels. Fails e.g. on the secure desktop (UAC, lock screen).
        if (!GetCursorPos(out var cursor))
            return false;

        // Monitor and DPI are queried every tick: cheap, and no cache to invalidate
        // after DPI or display configuration changes.
        var monitor = MonitorFromPoint(new POINT(0, 0), MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (monitor == 0 || !GetMonitorInfoW(monitor, ref info))
            return false;

        // DPI of the primary monitor itself, not of our window (which may be mid-transition).
        uint dpi = GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0
            ? dpiX
            : USER_DEFAULT_SCREEN_DPI;

        var top = info.rcMonitor.Top;
        if (cursor.Y < top || cursor.Y >= top + _options.EdgeThresholdPx)
            return false;

        // Same horizontal center as the window (DisplayService centers on rcWork).
        var work = info.rcWork;
        double centerX = work.Left + work.Width / 2.0;
        double halfWidthPx = _options.TriggerZoneWidthDip * dpi / USER_DEFAULT_SCREEN_DPI / 2;

        return Math.Abs(cursor.X - centerX) <= halfWidthPx;
    }
}
