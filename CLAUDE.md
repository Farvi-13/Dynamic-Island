# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

"Dynamic Island" for Windows: an iPhone-style pill at the top-center of the primary monitor. C# / WPF, .NET 10, TFM `net10.0-windows10.0.19041.0` (the Windows SDK TFM is what provides the WinRT projections such as `Windows.Media.Control`; no extra package is needed). Single project: `src/DynamicIsland`, solution `DynamicIsland.slnx`.

The user communicates in Ukrainian and develops in stages (plan → approval → implement → user tests manually → commit only after the user confirms). UI strings are Ukrainian.

## Commands

```powershell
dotnet build -warnaserror                      # build; the codebase is kept warning-free
dotnet run --project src/DynamicIsland         # run
```

- The app has no taskbar button and starts hidden (the pill appears only when the cursor hits the top edge above it). Exit via right-click on the pill → «Вийти», or `Stop-Process`.
- A running instance locks the output binaries: stop it before rebuilding.
- There is no test project yet. The view models are designed for unit tests (`IAppLifetime`, `IUiDispatcher`, `ICursorEdgeService`, `IMediaService`, `IVolumeService` are interfaces; time goes through `TimeProvider`, intended for `FakeTimeProvider`).

## Architecture

**Composition / lifetime (`App.xaml.cs`)**: Generic Host (`Host.CreateApplicationBuilder`), everything registered as singletons. `ShutdownMode=OnExplicitShutdown`. `OnStartup` is `async void` wrapped in try/catch (failure → MessageBox → `Shutdown(1)`); it starts the host, shows `IslandWindow`, starts `ICursorEdgeService`, then `await _host.WaitForShutdownAsync()` and calls `Shutdown(0)`. Exiting is done via `IAppLifetime.Shutdown()` → `IHostApplicationLifetime.StopApplication()`; view models never touch `Application`. `MediaService` is registered once and exposed both as `IMediaService` and as a hosted service.

**Window (`Views/IslandWindow`)**: fixed-size transparent layered window (expanded size + 16 DIP overshoot margin). The window never moves or resizes during animations; only the inner `Border` ("Pill") animates `Width`/`Height` (expand/collapse) and `TranslateTransform.Y` (auto-hide). Alpha-0 pixels are hit-test transparent, so the empty area passes clicks through. Do not give the window or layout containers a non-null, non-`Transparent` background. Code-behind is only Win32 glue: `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` plus a `WM_MOUSEACTIVATE → MA_NOACTIVATE` hook (no Alt+Tab, never steals focus), and forwarding hover/context-menu state to the VM. Buttons must stay `Focusable=False` (see the `IconButton` style in `Resources/Styles.xaml`).

**DPI**: `app.manifest` declares PerMonitorV2. Positioning (`DisplayService`) works in physical pixels via `SetWindowPos(... SWP_NOSIZE ...)`; WPF owns the size. Re-positioning happens on `OnDpiChanged` (deferred with `DispatcherPriority.Loaded` so WPF applies the new size first) and on `SystemEvents.DisplaySettingsChanged`. All P/Invoke lives in `Interop/NativeMethods.cs` (`[LibraryImport]`, hence `AllowUnsafeBlocks`).

**Geometry and settings**: `IslandMetrics` holds the pill and window sizes in DIP and is the single source of truth. `App.xaml` re-exposes them as resources via `x:Static`, which XAML uses through `StaticResource`. `IslandOptions` (`IOptions<IslandOptions>`) holds the behaviour timings (show/hide delays, cursor poll interval, trigger zone).

**State in `IslandViewModel`**:
- `IsExpanded = IsHovered || IsMenuOpen`
- `IsShown`: set after the cursor stays in the trigger zone for `ShowDelay`, or immediately when `IsExpanded`. Cleared after `HideDelay` once nothing keeps it open.

Delays use `TimeProvider.CreateTimer`, and the callbacks hop to the UI thread via `IUiDispatcher.Post`. A per-timer generation counter drops callbacks that were already queued when their timer got cancelled. XAML animates purely from `DataTrigger`s on these properties.

**Cursor edge (`CursorEdgeService`)**: a `DispatcherTimer` (UI thread) polls `GetCursorPos` and compares it with the primary monitor's `rcMonitor.top` and a centered zone (`TriggerZoneWidthDip` scaled by `GetDpiForMonitor`). It reports only the raw in/out state; all delay logic lives in the VM.

**Media (`MediaService` → `MediaViewModel`)**:
- `MediaService` wraps `GlobalSystemMediaTransportControlsSessionManager`. It has no WPF dependency and publishes `MediaInfo?` (`null` = nothing playing).
- **Locking:** all of its state, and raising `MediaChanged`, happens under a single `Lock _gate`. No `Interlocked`.
- **Stale results:** each refresh takes `++_refreshVersion`, and a result is published only if its version is still current. Session switches and `StopAsync` also bump the version.
- **IsPlaying** is read at publish time. `PlaybackInfoChanged` republishes `_current with { IsPlaying }` without reloading the cover.
- **Event threading:** `MediaChanged` fires on WinRT background threads while the lock is held. Handlers must only queue work.
- **Thumbnail contract:** the same `byte[]` reference means the same picture. The service reuses the previous array when the bytes are identical, so `MediaViewModel` skips re-decoding by reference.
- **UI side:** `MediaViewModel` (exposed as `IslandViewModel.Media`) applies updates on the UI thread and builds a frozen `BitmapImage` (`DecodePixelWidth=160`).
- **Content layers:** `CollapsedMediaView` / `ExpandedMediaView` are cross-faded on `IsExpanded`. `IsHitTestVisible` is toggled with the state, because `Opacity=0` still hit-tests in WPF. The expanded view has a fixed size (`ExpandedMediaWidth`×`ExpandedHeight`, 372×180) so text doesn't re-wrap while the pill animates.

**Volume (`VolumeService` → `VolumeViewModel`)**:
- `VolumeService` uses Core Audio via the `NAudio.Wasapi` package for the default render device (`Role.Multimedia`). It has no WPF dependency and publishes `VolumeInfo?` (`null` = no output device, and the column is hidden). It follows the same single-`Lock _gate` rule as `MediaService`.
- **COM apartment:** COM objects are created inside `Task.Run` (MTA), never on the STA UI thread.
- **No COM release under the lock:** never `Dispose`, `Unregister…` or `-=` while holding `_gate`. Swap the references under the lock and release them outside it.
- **Default device switch:** `IMMNotificationClient.OnDefaultDeviceChanged` only queues `AttachDefaultDevice` on the pool, because Core Audio forbids calling the enumerator inside the callback. Attaches are versioned by `_deviceVersion`, and notifications from a replaced device carry an old version and are dropped.
- **Own changes are not echoed:** `AudioEndpointVolume.NotificationGuid = EventContext`, and notifications with that context are ignored. `SetLevel` / `SetMuted` update `Current` silently, and `VolumeViewModel` updates its own state optimistically.
- **UI side:** in the VM, `_applying` stops service-originated updates from being sent back to the service. Moving the slider unmutes, as in the Windows flyout.
- **Layout:** `VolumeView` sits in the expanded layer next to `ExpandedMediaView`. Its width is `IslandMetrics.VolumeColumnWidth`, and `ExpandedMediaWidth` is what remains for media. Volume changes never show or expand the island.

**Threading rule**: events from background threads reach view models only through `IUiDispatcher.Post` (`WpfUiDispatcher` → `Dispatcher.BeginInvoke`).
