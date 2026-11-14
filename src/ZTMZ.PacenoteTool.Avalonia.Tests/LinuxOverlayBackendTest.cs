#if !WINDOWS
using Avalonia.Headless.XUnit;
using Xunit;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Avalonia.Tests;

public class LinuxOverlayBackendTest
{
    [AvaloniaFact]
    public async Task LinuxHostProvidesModeConfirmationAndReleasesItOnShutdown()
    {
        var previousConfirmation = OverlayBackendSettings.ConfirmSelection;
        var previousHud = Config.Instance.UI_ShowHud;
        var root = Path.Combine(Path.GetTempPath(), "ztmz-overlay-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Config.Instance.UI_ShowHud = false;
            OverlayBackendSettings.ConfirmSelection = null;
            using var tool = new ZTMZPacenoteTool();
            using (var host = new LinuxNativeOverlayHost(tool, root, root))
            {
                var confirmation = OverlayBackendSettings.ConfirmSelection;
                Assert.NotNull(confirmation);
                Assert.Equal<Func<Func<bool>, Task<bool>>>(OverlayBackendDialogs.ConfirmAsync, confirmation);
                // An outdated selection must not open a dialog after a mode change.
                Assert.False(await confirmation(() => false));
            }
            Assert.Null(OverlayBackendSettings.ConfirmSelection);
        }
        finally
        {
            OverlayBackendSettings.ConfirmSelection = previousConfirmation;
            Config.Instance.UI_ShowHud = previousHud;
            Directory.Delete(root, recursive: true);
        }
    }
}
#endif
