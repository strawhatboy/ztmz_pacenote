#if !WINDOWS
using Xunit;
using ZTMZ.PacenoteTool.Avalonia.Services;

namespace ZTMZ.PacenoteTool.Avalonia.Tests;

public class LinuxGameWindowTrackerTest
{
    [Fact]
    public void ProtonWindowMatchesSteamIdentityWhenActivityPidBelongsToLauncher()
    {
        Assert.True(LinuxGameWindowTracker.Matches("WRC7", 621830, 100, 200,
            "steam_app_621830\0steam_app_621830\0", null));
        Assert.False(LinuxGameWindowTracker.Matches("WRC7", 621830, 100, 200,
            "steam_app_1849250\0steam_app_1849250\0", "WRC.exe"));
        Assert.False(LinuxGameWindowTracker.Matches("WRC7", 621830, 100, 200,
            "steam_app_6218301\0", "steam"));
    }

    [Fact]
    public void WindowWithoutSteamClassCanUseNativePidOrExactExecutable()
    {
        Assert.True(LinuxGameWindowTracker.Matches("WRC7", 621830, 100, 100, "", null));
        Assert.True(LinuxGameWindowTracker.Matches("WRC7", 621830, 100, 200, "Wine\0", "wrc7.exe"));
        Assert.False(LinuxGameWindowTracker.Matches("WRC7", 621830, 100, 200, "Wine\0", "WRC7Launcher.exe"));
        Assert.False(LinuxGameWindowTracker.Matches("", null, 0, 0, "", ""));
    }
}
#endif
