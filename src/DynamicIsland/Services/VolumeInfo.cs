namespace DynamicIsland.Services;

/// <summary>Master volume of the default output device.</summary>
/// <param name="Level">Scalar volume, 0..1.</param>
/// <param name="IsMuted">Whether the device is muted.</param>
public sealed record VolumeInfo(float Level, bool IsMuted);
