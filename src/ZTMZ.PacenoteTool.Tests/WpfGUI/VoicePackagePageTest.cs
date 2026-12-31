using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.WpfGUI.Models;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;

namespace ZTMZ.PacenoteTool.Tests.WpfGUI;

public class VoicePackagePageTest
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UninstallRestoresOnlyTheRemovedDownloadWhileAnotherPackageIsBusy(bool installing)
    {
        using var tool = new ZTMZPacenoteTool();
        var page = new VoicePageVM(tool, new VoicePackagePageVM(tool), null!, null!, null!);
        var active = new CodriverPackageUpdateFile
        {
            Id = "busy", IsDownloading = !installing, IsInstalling = installing, DownloadProgress = 0.65f
        };
        page.VoicePackages.Add(active);
        CoDriverPackageUpdateStatus[] cached =
        [
            new(new() { id = "busy" }, false, true, "", ""),
            new(new() { id = "removed", version = "2.0", url = "https://example.org/voice.zpak" }, false, true, "", ""),
            new(new() { id = "other" }, false, true, "", "")
        ];

        page.RestoreDownloadAfterUninstall("REMOVED", cached);

        Assert.Equal(2, page.VoicePackages.Count);
        Assert.Same(active, Assert.Single(page.VoicePackages, p => p.Id == "busy"));
        Assert.Equal(0.65f, active.DownloadProgress);
        var restored = Assert.Single(page.VoicePackages, p => p.Id == "removed");
        Assert.True(restored.NeedDownload);
        Assert.False(restored.IsAvailable);
        Assert.Equal("2.0", restored.Version);
        Assert.Equal("https://example.org/voice.zpak", restored.Url);

        // An older cache read must not replace a new download or a reinstalled package.
        restored.IsDownloading = true;
        page.RestoreDownloadAfterUninstall("removed", cached);
        Assert.Same(restored, Assert.Single(page.VoicePackages, p => p.Id == "removed"));
        page.VoicePackages.Remove(restored);
        tool.CoDriverPackages.Add(new CoDriverPackage { Info = new() { id = "REMOVED" } });
        page.RestoreDownloadAfterUninstall("removed", cached);
        Assert.Same(active, Assert.Single(page.VoicePackages));
    }

    [Fact]
    public void PreviewButtonsUseTheSameTakeOrderAsTheVoiceLibraryAndEditor()
    {
        var package = new CoDriverPackage();
        package.id2tokensPath[42] = new(["3.ogg", "1.ogg", "2.ogg"]);
        var files = VoicePackagePageVM.GetPreviewFiles(package, 42);
        Assert.Equal(new[] { 1, 2, 3 }, files.Select(file => file.Index));
        Assert.Equal(new[] { "1.ogg", "2.ogg", "3.ogg" }, files.Select(file => file.FilePath));
        Assert.Empty(VoicePackagePageVM.GetPreviewFiles(package, 43));
    }

    [Fact]
    public void ExportResolvesTheSelectedLegacyFolderInsteadOfTheFirstEmptyId()
    {
        using var tool = new ZTMZPacenoteTool();
        var page = new VoicePageVM(tool, new VoicePackagePageVM(tool), null!, null!, null!);
        var first = new CoDriverPackage { Info = new() { Path = "first" } };
        var second = new CoDriverPackage { Info = new() { Path = "second" } };
        tool.CoDriverPackages.Add(first);
        tool.CoDriverPackages.Add(second);
        var card = new CodriverPackageUpdateFile(second.Info);
        Assert.Same(second, page.ResolveExportPackage(card));
        tool.CoDriverPackages.Remove(second);
        Assert.Null(page.ResolveExportPackage(card));
    }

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
        Assert.False(page.CanUninstall);
        tool.CoDriverPackages[0] = replacement;
        page.SelectPackage(path, canUninstall: true);
        Assert.Same(replacement, page.CodriverPackage);
        Assert.True(page.CanCreateProject);
        Assert.True(page.CanUninstall);
        Assert.Equal("2.0", new CodriverPackageUpdateFile(replacement.Info).Version);
        page.DataContent.Add("stale recording");
        tool.CoDriverPackages.Clear();
        page.SelectPackage(path);
        Assert.False(page.CanCreateProject);
        Assert.False(page.CanUninstall);
        Assert.Empty(page.DataContent);
        Assert.Null(page.CodriverPackage);
        Assert.Empty(page.HeaderContent);
    }
}
