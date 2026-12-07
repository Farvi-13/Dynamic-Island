namespace DynamicIsland;

/// <summary>Behaviour settings, resolved via <c>IOptions&lt;IslandOptions&gt;</c>.</summary>
public sealed class IslandOptions
{
    /// <summary>How long the cursor must stay in the trigger zone before the island appears.</summary>
    public TimeSpan ShowDelay { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>How long after the cursor leaves (and nothing holds it open) the island hides.</summary>
    public TimeSpan HideDelay { get; set; } = TimeSpan.FromMilliseconds(700);

    public TimeSpan CursorPollInterval { get; set; } = TimeSpan.FromMilliseconds(50);

    /// <summary>Number of top pixel rows of the primary monitor treated as the "edge".</summary>
    public int EdgeThresholdPx { get; set; } = 2;

    /// <summary>Width of the trigger zone, centered on the primary monitor.</summary>
    public double TriggerZoneWidthDip { get; set; } = IslandMetrics.ExpandedWidth;
}
