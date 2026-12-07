namespace DynamicIsland.Services;

/// <summary>
/// Reports whether the cursor is pressed against the top edge of the primary monitor,
/// inside the trigger zone above the island. Raw state only: no delays.
/// </summary>
public interface ICursorEdgeService
{
    bool IsInTriggerZone { get; }

    /// <summary>Raised when <see cref="IsInTriggerZone"/> changes. Always raised on the UI thread.</summary>
    event EventHandler? TriggerZoneChanged;

    /// <summary>Starts polling. Must be called on the UI thread.</summary>
    void Start();
}
