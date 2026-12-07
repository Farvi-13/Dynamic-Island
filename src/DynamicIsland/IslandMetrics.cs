namespace DynamicIsland;

/// <summary>
/// Island geometry in DIP. Single source of truth for XAML (via x:Static in App.xaml)
/// and for services (e.g. the cursor trigger zone width).
/// </summary>
public static class IslandMetrics
{
    public const double CollapsedWidth = 160;
    public const double CollapsedHeight = 36;
    public const double ExpandedWidth = 420;
    public const double ExpandedHeight = 180;

    /// <summary>Extra room around the expanded pill so the BackEase overshoot is never clipped.</summary>
    public const double OvershootMargin = 16;

    public const double WindowWidth = ExpandedWidth + 2 * OvershootMargin;
    public const double WindowHeight = ExpandedHeight + OvershootMargin;

    /// <summary>Vertical offset of the hidden (collapsed) pill: fully above the window's top edge.</summary>
    public const double HiddenOffsetY = -(CollapsedHeight + 8);
}
