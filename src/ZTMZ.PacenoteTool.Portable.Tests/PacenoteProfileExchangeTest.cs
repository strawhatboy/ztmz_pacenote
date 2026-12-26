using System.Text.Json;
using ZTMZ.PacenoteTool.Base;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class PacenoteProfileExchangeTest : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ztmz-share-" + Guid.NewGuid().ToString("N"));

    private sealed class Paths(string root) : IApplicationPaths
    {
        public string DataRoot => root;
        public string GetPath(string path) => Path.Combine(root, path);
        public bool IsPortable => true;
        public void SetDataRootForNextLaunch(string folderPath) => throw new NotSupportedException();
    }

    [Fact]
    public async Task SharesOnlyScriptsAndRequiresExplicitActivation()
    {
        var profiles = new PacenoteProfiles(new Paths(_root));
        var folder = Directory.CreateDirectory(Path.Combine(profiles.Folder("personal"), "Game", "Group"));
        const string script = "@author 李\r\n0,go\r\n42.5,3_right # 🔴\r\n";
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "弯.pacenote"), script);
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "notes.txt"), "private");
        await File.WriteAllTextAsync(Path.Combine(profiles.Folder("personal"), "loose.pacenote"), "private");
        var path = Path.Combine(_root, "road.ztmzprofile");
        await profiles.ExportAsync("personal", path);
        var text = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain(_root, text);
        Assert.DoesNotContain("private", text);
        using var doc = JsonDocument.Parse(text);
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        Assert.Equal("Game/Group/弯.pacenote", doc.RootElement.GetProperty("stages")[0].GetProperty("path").GetString());
        Assert.Equal("友達", await profiles.ImportAsync(path, "友達"));
        Assert.Equal("personal", profiles.Active);
        Assert.True(File.Exists(Path.Combine(profiles.Folder("友達"), PacenoteProfiles.ManagedMarker)));
        Assert.Equal(script, await File.ReadAllTextAsync(Path.Combine(profiles.Folder("友達"), "Game", "Group", "弯.pacenote")));
        await Assert.ThrowsAsync<IOException>(() => profiles.ImportAsync(path, "友達"));
        await Assert.ThrowsAsync<IOException>(() => profiles.ImportAsync(path, "default"));
        profiles.Select("友達");
        Assert.Equal("友達", new PacenoteProfiles(new Paths(_root)).Active);
    }

    [Theory]
    [InlineData("../default/stage.pacenote")]
    [InlineData("Game/../stage.pacenote")]
    [InlineData("Game/CON.pacenote")]
    [InlineData("Game\\stage.pacenote")]
    [InlineData("Game/stage.exe")]
    [InlineData("game/STAGE.pacenote")]
    [InlineData("/Game/stage.pacenote")]
    public async Task InvalidStageRejectsWholePackage(string path)
    {
        Directory.CreateDirectory(_root);
        var profiles = new PacenoteProfiles(new Paths(_root));
        var file = Path.Combine(_root, "invalid.ztmzprofile");
        var entries = new[] { new { path = "Game/stage.pacenote", content = "0,go" }, new { path, content = "10,finish" } };
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new { version = 1, name = "Team", stages = entries }));
        await Assert.ThrowsAsync<IOException>(() => profiles.ImportAsync(file));
        Assert.False(Directory.Exists(profiles.Folder("Team")));
        Assert.False(File.Exists(Path.Combine(_root, "profiles", "default", "stage.pacenote")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
