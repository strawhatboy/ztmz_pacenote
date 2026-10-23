namespace ZTMZ.PacenoteTool.UI.Windows
{
    public enum NativeOverlayState
    {
        Unavailable,
        Disabled,
        NoDashboard,
        Ready,
        Active,
        Preview
    }

    public readonly record struct NativeOverlayStatus(
        NativeOverlayState State,
        bool IsVisible);

    public static class NativeOverlayVisibilityPolicy
    {
        public static NativeOverlayStatus Resolve(
            bool isOverlayReady,
            bool isPreviewActive,
            bool isNativeHudEnabled,
            bool isStageActive,
            bool hasNativeDashboard)
        {
            var result = ZTMZ.PacenoteTool.Base.Game.OverlayVisibilityPolicy.Resolve(
                isOverlayReady, isPreviewActive, isNativeHudEnabled, isStageActive, hasNativeDashboard);
            return new NativeOverlayStatus(System.Enum.Parse<NativeOverlayState>(result.State), result.IsVisible);
        }
    }
}
