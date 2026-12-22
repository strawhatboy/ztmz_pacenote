using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.WpfGUI.Models;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;

namespace ZTMZ.PacenoteTool.Tests.WpfGUI;

public class VoicePackagePageTest
{
    [Fact]
    public void ReopeningTheSameFolderPicksUpTheNewPackageAndClearsRemovedPackages()
    {
        using var tool = new global::ZTMZ.PacenoteTool.Core.ZTMZPacenoteTool();
        var page = new VoicePackagePageVM(tool);
        var path = AppContext.BaseDirectory;
        var original = new CoDriverPackage { Info = new() { Path = path, name = "Old", version = "1.0" } };
        var replacement = new CoDriverPackage { Info = new() { Path = path, name = "New", version = "2.0" } };
        tool.CoDriverPackages.Add(original);
        page.SelectPackage(path);
        Assert.Same(original, page.CodriverPackage);
        tool.CoDriverPackages[0] = replacement;
        page.SelectPackage(path);
        Assert.Same(replacement, page.CodriverPackage);
        Assert.True(page.CanCreateProject);
        Assert.Equal("2.0", new CodriverPackageUpdateFile(replacement.Info).Version);
        tool.CoDriverPackages.Clear();
        page.SelectPackage(path);
        Assert.False(page.CanCreateProject);
        Assert.Null(page.CodriverPackage);
        Assert.Empty(page.HeaderContent);
    }
}
