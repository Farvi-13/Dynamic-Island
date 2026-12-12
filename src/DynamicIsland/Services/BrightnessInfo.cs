namespace DynamicIsland.Services;

/// <summary>Brightness of the built-in display.</summary>
/// <param name="Level">Brightness in percent, 0..100.</param>
public sealed record BrightnessInfo(int Level);
