using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace DynamicIsland.Services;

/// <summary>
/// Master volume of the default output device via Core Audio (NAudio). Knows nothing about WPF.
/// </summary>
/// <remarks>
/// <para>
/// Synchronization: every read and write of <see cref="_enumerator"/>, <see cref="_attachment"/>,
/// <see cref="_current"/>, <see cref="_deviceVersion"/> and <see cref="_stopped"/>, as well as raising
/// <see cref="VolumeChanged"/>, happens under <see cref="_gate"/> only.
/// </para>
/// <para>
/// COM objects are never released or unsubscribed while holding <see cref="_gate"/>: unregistering a
/// callback may wait for a callback that is already running and blocked on the lock (deadlock).
/// </para>
/// <para>
/// COM objects are created on the thread pool (MTA), never on the STA UI thread: otherwise every call
/// from a callback thread would be marshalled into the UI thread's message loop.
/// </para>
/// </remarks>
public sealed class VolumeService : IVolumeService, IHostedService
{
    /// <summary>Tags our own changes, so their notifications can be told apart and dropped.</summary>
    private static readonly Guid EventContext = Guid.NewGuid();

    private readonly ILogger<VolumeService> _logger;
    private readonly NotificationClient _notificationClient;

    private readonly Lock _gate = new();
    private MMDeviceEnumerator? _enumerator;
    private Attachment? _attachment;
    private VolumeInfo? _current;
    private long _deviceVersion; // only the attach holding the latest version may install its device
    private bool _stopped;

    public VolumeService(ILogger<VolumeService> logger)
    {
        _logger = logger;
        _notificationClient = new NotificationClient(this);
    }

    public VolumeInfo? Current
    {
        get
        {
            lock (_gate)
                return _current;
        }
    }

    public event EventHandler<VolumeInfo?>? VolumeChanged;

    public Task StartAsync(CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            try
            {
                var enumerator = new MMDeviceEnumerator();

                lock (_gate)
                {
                    if (!_stopped)
                    {
                        _enumerator = enumerator;
                        enumerator = null;
                    }
                }

                if (enumerator is not null)
                {
                    enumerator.Dispose(); // stopped while starting
                    return;
                }

                _enumerator!.RegisterEndpointNotificationCallback(_notificationClient);
                AttachDefaultDevice();
            }
            catch (Exception ex)
            {
                // Broken audio stack must not prevent the island from starting: the volume column stays hidden.
                _logger.LogWarning(ex, "Core Audio is unavailable; volume control is disabled");
            }
        }, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken)
    {
        MMDeviceEnumerator? enumerator;
        Attachment? attachment;
        lock (_gate)
        {
            if (_stopped)
                return Task.CompletedTask;

            _stopped = true;
            _deviceVersion++; // in-flight attaches must not install a device after stop

            enumerator = _enumerator;
            attachment = _attachment;
            _enumerator = null;
            _attachment = null;
        }

        // Outside the lock (see remarks).
        if (enumerator is not null)
        {
            try
            {
                enumerator.UnregisterEndpointNotificationCallback(_notificationClient);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to unregister the endpoint notification callback");
            }
        }

        Release(attachment);
        enumerator?.Dispose();
        return Task.CompletedTask;
    }

    public void SetLevel(float level)
    {
        level = Math.Clamp(level, 0f, 1f);
        Change(endpoint => endpoint.MasterVolumeLevelScalar = level, info => info with { Level = level }, "level");
    }

    public void SetMuted(bool muted) =>
        Change(endpoint => endpoint.Mute = muted, info => info with { IsMuted = muted }, "mute");

    private void Change(Action<AudioEndpointVolume> apply, Func<VolumeInfo, VolumeInfo> update, string name)
    {
        AudioEndpointVolume endpoint;
        lock (_gate)
        {
            if (_stopped || _attachment is null || _current is null)
                return;

            endpoint = _attachment.Device.AudioEndpointVolume;
            _current = update(_current); // silently: the caller already knows the new value
        }

        try
        {
            // NotificationGuid is EventContext, so the resulting notification is recognized as ours.
            apply(endpoint);
        }
        catch (Exception ex)
        {
            // The device may have been removed or released between the click and the call.
            _logger.LogDebug(ex, "Setting volume {Name} failed", name);
        }
    }

    /// <summary>(Re)subscribes to the current default output device. Fire-and-forget safe: never throws.</summary>
    private void AttachDefaultDevice()
    {
        long version;
        MMDeviceEnumerator enumerator;
        lock (_gate)
        {
            if (_stopped || _enumerator is null)
                return;

            version = ++_deviceVersion;
            enumerator = _enumerator;
        }

        // Null = no output device (or it could not be opened): the volume column gets hidden.
        Attachment? fresh = OpenDefaultDevice(enumerator, version);

        Attachment? old;
        lock (_gate)
        {
            if (_stopped || version != _deviceVersion)
            {
                // A newer attach or stop happened meanwhile: drop this device.
                old = fresh;
            }
            else
            {
                old = _attachment;
                _attachment = fresh;
                // Read under the lock, so that it is ordered with notifications (which publish under it too).
                PublishLocked(fresh is null ? null : ReadVolume(fresh.Device.AudioEndpointVolume));
            }
        }

        Release(old); // outside the lock (see remarks)
    }

    private Attachment? OpenDefaultDevice(MMDeviceEnumerator enumerator, long version)
    {
        MMDevice? device = null;
        try
        {
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                return null;

            device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            AudioEndpointVolumeNotificationDelegate handler = data => OnVolumeNotification(data, version);

            var endpoint = device.AudioEndpointVolume;
            endpoint.NotificationGuid = EventContext;
            endpoint.OnVolumeNotification += handler;
            return new Attachment(device, handler);
        }
        catch (Exception ex)
        {
            // Typically the device went away mid-call; the next default-device notification fixes the state.
            _logger.LogDebug(ex, "Failed to open the default output device");
            device?.Dispose();
            return null;
        }
    }

    private VolumeInfo? ReadVolume(AudioEndpointVolume endpoint)
    {
        try
        {
            return new VolumeInfo(endpoint.MasterVolumeLevelScalar, endpoint.Mute);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to read the volume of the default output device");
            return null;
        }
    }

    // COM thread.
    private void OnVolumeNotification(AudioVolumeNotificationData data, long version)
    {
        lock (_gate)
        {
            // Late notification from a replaced device, or our own change echoed back: ignore.
            if (_stopped || version != _deviceVersion || data.EventContext == EventContext)
                return;

            PublishLocked(new VolumeInfo(data.MasterVolume, data.Muted));
        }
    }

    // COM thread. Must not call the enumerator from here (Core Audio rule), so the work is moved to the pool.
    private void OnDefaultDeviceChanged(DataFlow flow, Role role)
    {
        // Windows raises this once per role; react to one of them only.
        if (flow == DataFlow.Render && role == Role.Multimedia)
            _ = Task.Run(AttachDefaultDevice);
    }

    private void Release(Attachment? attachment)
    {
        if (attachment is null)
            return;

        try
        {
            attachment.Device.AudioEndpointVolume.OnVolumeNotification -= attachment.Handler;
            attachment.Device.Dispose(); // also disposes its AudioEndpointVolume (unregisters the COM callback)
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to release an audio device");
        }
    }

    private void PublishLocked(VolumeInfo? info)
    {
        if (Equals(_current, info))
            return;

        _current = info;
        VolumeChanged?.Invoke(this, info);
    }

    private sealed record Attachment(MMDevice Device, AudioEndpointVolumeNotificationDelegate Handler);

    private sealed class NotificationClient(VolumeService owner) : IMMNotificationClient
    {
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) =>
            owner.OnDefaultDeviceChanged(flow, role);

        public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }

        public void OnDeviceAdded(string pwstrDeviceId) { }

        public void OnDeviceRemoved(string deviceId) { }

        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
