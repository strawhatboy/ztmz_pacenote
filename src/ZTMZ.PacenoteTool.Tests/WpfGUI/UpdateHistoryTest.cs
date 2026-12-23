using ZTMZ.PacenoteTool.WpfGUI.ViewModels;

namespace ZTMZ.PacenoteTool.Tests.WpfGUI;

public class UpdateHistoryTest
{
    [Fact]
    public void BetaHistoryUsesTheReadersLanguageAndRetainsTheChineseArchive()
    {
        var root = AppContext.BaseDirectory;
        var chinese = SettingsVM.UpdateHistoryPath(root, true, "zh-CN");
        var english = SettingsVM.UpdateHistoryPath(root, true, "en-US");
        Assert.Equal("更新记录beta.txt", Path.GetFileName(chinese));
        Assert.Equal("更新记录beta.en-us.txt", Path.GetFileName(english));
        Assert.Equal(english, SettingsVM.UpdateHistoryPath(root, true, "de-de"));
        Assert.Equal("更新记录.txt", Path.GetFileName(SettingsVM.UpdateHistoryPath(root, false, "en-us")));
        var archive = File.ReadAllLines(chinese);
        var local = File.ReadAllLines(Path.Join(root, "更新记录beta.zh-cn.txt"));
        var translated = File.ReadAllLines(english);
        Assert.Equal(local[0], translated[0]);
        var nextHeader = Array.FindIndex(local, 1, line => line.StartsWith("v", StringComparison.Ordinal));
        Assert.True(nextHeader > 1);
        Assert.Equal(local[..nextHeader], archive[..nextHeader]);
        Assert.NotEqual(local[2], translated[2]);
    }

    [Fact]
    public void MissingTranslationFallsBackToTheBundledArchive()
    {
        var empty = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert.Equal(Path.Join(empty, "更新记录beta.txt"), SettingsVM.UpdateHistoryPath(empty, true, "en-us"));
    }
}
