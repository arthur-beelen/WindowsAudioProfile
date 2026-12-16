using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace WindowsAudioProfile.Core.Audio;

/// <summary>
/// Tells when audio settings change anywhere in Windows: default device, device properties
/// (format, enhancements, spatial sound) or the volume of the default device.
/// </summary>
public sealed class AudioChangeMonitor : IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private MMDevice? _volumeDevice; // kept alive, or its volume notifications stop

    /// <summary>
    /// Raised on a Windows audio thread, often many times in a row. Handlers must return quickly
    /// and must not call audio functions directly, because that can deadlock.
    /// </summary>
    public event Action? Changed;

    public AudioChangeMonitor()
    {
        _enumerator.RegisterEndpointNotificationCallback(this);
        FollowDefaultDeviceVolume();
    }

    /// <summary>Follows the volume of the current default device. Call after <see cref="Changed"/>.</summary>
    public void FollowDefaultDeviceVolume()
    {
        try
        {
            MMDevice? device = _enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
                ? _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
                : null;
            if (device?.ID == _volumeDevice?.ID)
            {
                device?.Dispose();
                return;
            }

            StopFollowingVolume();
            if (device is not null)
            {
                device.AudioEndpointVolume.OnVolumeNotification += OnVolumeChanged;
                _volumeDevice = device;
            }
        }
        catch
        {
            // The device vanished meanwhile; the notification about that triggers another attempt.
        }
    }

    private void StopFollowingVolume()
    {
        if (_volumeDevice is not { } device)
            return;
        _volumeDevice = null;
        try
        {
            device.AudioEndpointVolume.OnVolumeNotification -= OnVolumeChanged;
            device.Dispose();
        }
        catch
        {
            // An unplugged device can fail to unregister; there is nothing left to clean up then.
        }
    }

    private void OnVolumeChanged(AudioVolumeNotificationData data) => Changed?.Invoke();

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => Changed?.Invoke();
    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState) => Changed?.Invoke();
    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId) => Changed?.Invoke();
    void IMMNotificationClient.OnDeviceRemoved(string deviceId) => Changed?.Invoke();
    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, NAudio.CoreAudioApi.PropertyKey key) => Changed?.Invoke();

    public void Dispose()
    {
        StopFollowingVolume();
        _enumerator.UnregisterEndpointNotificationCallback(this);
        _enumerator.Dispose();
    }
}
