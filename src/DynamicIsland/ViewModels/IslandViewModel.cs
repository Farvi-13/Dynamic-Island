using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicIsland.Services;
using Microsoft.Extensions.Options;

namespace DynamicIsland.ViewModels;

public sealed partial class IslandViewModel : ObservableObject
{
    private readonly ICursorEdgeService _cursorEdge;
    private readonly TimeProvider _timeProvider;
    private readonly IUiDispatcher _ui;
    private readonly IslandOptions _options;

    // Pending delays. A generation counter guards against callbacks that were already
    // queued on the dispatcher when the timer got cancelled.
    private ITimer? _showTimer;
    private ITimer? _hideTimer;
    private int _showGeneration;
    private int _hideGeneration;

    /// <summary>One wheel notch (WPF's Mouse.MouseWheelDeltaForOneLine; kept here to stay WPF-free).</summary>
    private const int WheelNotch = 120;

    private int _wheelAccumulator;

    public IslandViewModel(
        AppMenuViewModel menu,
        ICursorEdgeService cursorEdge,
        TimeProvider timeProvider,
        IUiDispatcher ui,
        IOptions<IslandOptions> options,
        MediaViewModel media,
        VolumeViewModel volume,
        BrightnessViewModel brightness,
        SystemStatsViewModel systemStats)
    {
        Menu = menu;
        Media = media;
        SystemStats = systemStats;
        // Volume and brightness changes never show or expand the island by themselves.
        Volume = volume;
        Brightness = brightness;
        _cursorEdge = cursorEdge;
        _timeProvider = timeProvider;
        _ui = ui;
        _options = options.Value;

        // The view model is an app-lifetime singleton, so it never unsubscribes.
        _cursorEdge.TriggerZoneChanged += OnTriggerZoneChanged;
    }

    /// <summary>App menu (autostart, exit), shared with the tray icon.</summary>
    public AppMenuViewModel Menu { get; }

    public MediaViewModel Media { get; }

    public VolumeViewModel Volume { get; }

    public BrightnessViewModel Brightness { get; }

    public SystemStatsViewModel SystemStats { get; }

    /// <summary>
    /// Page shown in the left part of the expanded island. Kept for the whole session
    /// (this view model is a singleton), so re-expanding opens the last page.
    /// </summary>
    [ObservableProperty]
    public partial ExpandedPage CurrentPage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExpanded))]
    public partial bool IsHovered { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExpanded))]
    public partial bool IsMenuOpen { get; set; }

    /// <summary>
    /// The island stays expanded while hovered or while its context menu is open.
    /// Later stages add more reasons (new track, notification, ...).
    /// </summary>
    public bool IsExpanded => IsHovered || IsMenuOpen;

    /// <summary>
    /// Whether the pill is visible: the cursor has been in the trigger zone for
    /// <see cref="IslandOptions.ShowDelay"/>, or the island is expanded.
    /// </summary>
    [ObservableProperty]
    public partial bool IsShown { get; private set; }

    [RelayCommand]
    private void ShowPage(ExpandedPage page) => CurrentPage = page;

    /// <summary>
    /// Mouse wheel over the pages. Deltas are accumulated up to one notch, because touchpads send many
    /// small events. Up (positive) goes to the previous page, down to the next one; no wrap-around.
    /// </summary>
    public void ScrollPages(int wheelDelta)
    {
        if (wheelDelta == 0)
            return;

        if (Math.Sign(wheelDelta) != Math.Sign(_wheelAccumulator))
            _wheelAccumulator = 0; // direction changed: start over

        _wheelAccumulator += wheelDelta;
        if (Math.Abs(_wheelAccumulator) < WheelNotch)
            return;

        _wheelAccumulator = 0;
        var target = (ExpandedPage)((int)CurrentPage + (wheelDelta > 0 ? -1 : 1));
        if (Enum.IsDefined(target))
            CurrentPage = target;
    }

    partial void OnCurrentPageChanged(ExpandedPage value) => UpdateStatsPolling();

    partial void OnIsHoveredChanged(bool value) => OnExpandReasonChanged(value);

    partial void OnIsMenuOpenChanged(bool value) => OnExpandReasonChanged(value);

    private void OnExpandReasonChanged(bool becameActive)
    {
        if (becameActive)
        {
            CancelHide();
            IsShown = true;
        }
        else
        {
            EvaluateHide();
        }

        UpdateStatsPolling();
    }

    /// <summary>System stats are polled only while the "System" page is actually visible.</summary>
    private void UpdateStatsPolling() =>
        SystemStats.IsActive = IsExpanded && CurrentPage == ExpandedPage.System;

    private void OnTriggerZoneChanged(object? sender, EventArgs e)
    {
        if (_cursorEdge.IsInTriggerZone)
        {
            CancelHide();
            if (!IsShown && _showTimer is null)
                StartShowTimer();
        }
        else
        {
            CancelShow();
            EvaluateHide();
        }
    }

    private bool ShouldHide => IsShown && !_cursorEdge.IsInTriggerZone && !IsExpanded;

    private void EvaluateHide()
    {
        if (!ShouldHide)
            CancelHide();
        else if (_hideTimer is null)
            StartHideTimer();
    }

    private void StartShowTimer()
    {
        int generation = ++_showGeneration;
        // TimeProvider.System fires on the thread pool: hop to the UI thread before touching state.
        _showTimer = _timeProvider.CreateTimer(
            _ => _ui.Post(() => OnShowElapsed(generation)), null, _options.ShowDelay, Timeout.InfiniteTimeSpan);
    }

    private void OnShowElapsed(int generation)
    {
        if (generation != _showGeneration)
            return;

        CancelShow();
        if (_cursorEdge.IsInTriggerZone)
            IsShown = true;
    }

    private void StartHideTimer()
    {
        int generation = ++_hideGeneration;
        _hideTimer = _timeProvider.CreateTimer(
            _ => _ui.Post(() => OnHideElapsed(generation)), null, _options.HideDelay, Timeout.InfiniteTimeSpan);
    }

    private void OnHideElapsed(int generation)
    {
        if (generation != _hideGeneration)
            return;

        CancelHide();
        if (ShouldHide)
            IsShown = false;
    }

    private void CancelShow()
    {
        _showGeneration++;
        _showTimer?.Dispose();
        _showTimer = null;
    }

    private void CancelHide()
    {
        _hideGeneration++;
        _hideTimer?.Dispose();
        _hideTimer = null;
    }
}
