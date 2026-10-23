namespace ZTMZ.PacenoteTool.Base.Game;

public readonly record struct OverlayVisibility(string State, bool IsVisible);

public static class OverlayVisibilityPolicy
{
    public static OverlayVisibility Resolve(bool ready, bool preview, bool enabled, bool stageActive, bool hasDashboard)
    {
        if (!preview && !enabled) return new("Disabled", false);
        if (!hasDashboard) return new("NoDashboard", false);
        if (!ready) return new("Unavailable", false);
        if (preview) return new("Preview", true);
        return stageActive ? new("Active", true) : new("Ready", false);
    }
}
