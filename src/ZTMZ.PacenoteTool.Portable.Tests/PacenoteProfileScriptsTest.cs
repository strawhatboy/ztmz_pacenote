using System.Text.Json;
using Xunit;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class PacenoteProfileScriptsTest : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ztmz-stage-profiles-").FullName;
    private readonly IApplicationPaths _paths;
    private readonly PacenoteProfiles _profiles;
    private readonly BasePacenoteReader _reader;
    private readonly DirtRally2 _game = new();

    public PacenoteProfileScriptsTest()
    {
        _paths = new AppLevelVariables(new Location(_root));
        _profiles = new PacenoteProfiles(_paths);
        _reader = new BasePacenoteReader(_paths);
    }

    private sealed class Location(string path) : IConfigurationLocation
    {
        public string GetConfiguredDataRoot() => path;
        public void SetConfiguredDataRoot(string path) => throw new NotSupportedException();
    }

    private string Stage(string profile, string? text = null, string track = "Stage")
    {
        var path = Path.Combine(_root, "profiles", profile, _game.Name, track + ".pacenote");
        if (text != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        return path;
    }

    [Fact]
    public async Task ViewingDoesNotPinAStageAndFirstSaveSurvivesAPackageUpdate()
    {
        var track = Path.Combine("Wales", "雨");
        var bundled = Stage("default", "35,go", track);
        var file = _profiles.Open(bundled);
        Assert.Equal(bundled, file.SourcePath);
        Assert.Equal(Stage("personal", track: track), file.SavePath);
        Assert.False(Directory.Exists(_profiles.Folder("personal")));
        Assert.Equal(bundled, _reader.GetScriptFileForReplaying("default", _game, track));

        var saved = await _profiles.SaveAsync(file, "80,finish\r\n");
        Assert.Equal("35,go", File.ReadAllText(bundled));
        Assert.Equal(file.SavePath, saved.SourcePath);
        File.WriteAllText(bundled, "45,go");
        Assert.Equal(saved.SourcePath, _profiles.Open(bundled).SourcePath);
        Assert.Equal(saved.SourcePath, _reader.GetScriptFileForReplaying("default", _game, track));
        Assert.Equal(bundled, _reader.GetScriptFileForReplaying("default", _game, track, false));
        Assert.Equal("80,finish\r\n", File.ReadAllText(saved.SourcePath));

        await _profiles.SaveAsync(saved, "90,finish");
        Assert.Equal("90,finish", File.ReadAllText(saved.SourcePath));
        Assert.Equal("45,go", File.ReadAllText(bundled));
    }

    [Fact]
    public async Task SaveAsAndConcurrentFirstSavesCannotSilentlyReplaceAnExistingOverride()
    {
        var bundled = Stage("default", "original");
        var stale = _profiles.Open(bundled);
        var first = await _profiles.SaveAsync(bundled, "first");
        await Assert.ThrowsAsync<IOException>(() => _profiles.SaveAsync(stale, "second"));
        await Assert.ThrowsAsync<IOException>(() => _profiles.SaveAsync(bundled, "third"));
        Assert.Equal("original", File.ReadAllText(bundled));
        Assert.Equal("first", File.ReadAllText(first.SavePath));
        Assert.Single(Directory.EnumerateFiles(Path.GetDirectoryName(first.SavePath)!));
    }

    [Fact]
    public async Task StaleSavesCannotReplaceEditsByAnotherHost()
    {
        var bundled = Stage("default", "stock");
        var personal = Stage("personal", "123,go");
        var opened = _profiles.Open(bundled);
        var lastWrite = File.GetLastWriteTimeUtc(personal);
        File.WriteAllText(personal, "999,go");
        File.SetLastWriteTimeUtc(personal, lastWrite);
        await Assert.ThrowsAsync<IOException>(() => _profiles.SaveAsync(opened, "555,go"));
        Assert.Equal("999,go", File.ReadAllText(personal));

        var updated = await _profiles.SaveAsync(_profiles.Open(personal), "101,go");
        updated = await _profiles.SaveAsync(updated, "102,go");
        File.Delete(personal);
        await Assert.ThrowsAsync<IOException>(() => _profiles.SaveAsync(updated, "103,go"));
        Assert.False(File.Exists(personal));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(personal)!));
        Assert.Equal("stock", File.ReadAllText(bundled));
    }

    [Fact]
    public async Task RemovedProfileFallsBackWithoutBeingRecreatedByAnOldWindow()
    {
        var bundled = Stage("default", "stock");
        _profiles.Create("old");
        _profiles.Select("old");
        var pending = _profiles.Open(bundled);
        var folder = _profiles.Folder("old");
        Directory.Delete(folder, true);
        Assert.Equal("personal", _profiles.Active);
        Assert.Equal(Stage("personal"), _profiles.Open(bundled).SavePath);
        await Assert.ThrowsAsync<IOException>(() => _profiles.SaveAsync(pending, "changed"));
        Assert.False(Directory.Exists(folder));
        Assert.Equal("stock", File.ReadAllText(bundled));
        _profiles.Select("personal");
        Assert.Equal("personal", _profiles.Selected);
        Assert.False(Directory.Exists(_profiles.Folder("personal")));
    }

    [Fact]
    public void MalformedSelectionCannotStopPlayback()
    {
        var bundled = Stage("default", "stock");
        File.WriteAllText(Path.Combine(_root, "profiles", "active-profile.json"), """{"name":"\ud803"}""");
        Assert.Equal("personal", _profiles.Active);
        Assert.Equal(bundled, _reader.GetScriptFileForReplaying("default", _game, "Stage"));
    }

    [Fact]
    public async Task SaveAsRequiresAGameButKeepsExistingLooseFilesEditable()
    {
        var loose = Path.Combine(Directory.CreateDirectory(_profiles.Folder("personal")).FullName, "loose.pacenote");
        await Assert.ThrowsAsync<IOException>(() => _profiles.SaveAsync(loose, "new"));
        Assert.False(File.Exists(loose));
        File.WriteAllText(loose, "old");
        await _profiles.SaveAsync(_profiles.Open(loose), "edited");
        Assert.Equal("edited", File.ReadAllText(loose));
    }

    [Fact]
    public void ExactLookupsKeepProfilePunctuationAndCannotLeaveTheRequestedProfile()
    {
        var named = Stage("Driver!", "named");
        Stage("Driver_", "wrong");
        Assert.Equal(named, _reader.GetScriptFileForReplaying("Driver!", _game, "Stage", false));
        var escaped = Path.Combine("..", "..", "Driver_", _game.Name, "Stage");
        Assert.Empty(_reader.GetScriptFileForReplaying("default", _game, escaped));
        Assert.Empty(_reader.GetScriptFileForReplaying("default", _game, escaped, false));
    }

    [Fact]
    public async Task SelectedProfileIsSparseAndAnOpenDocumentRetainsItsSaveDestination()
    {
        var bundled = Stage("default", "bundled");
        var personal = Stage("personal", "personal");
        var legacy = Stage("old", "legacy");
        var current = _profiles.Open(bundled);
        Assert.Equal(personal, _reader.GetScriptFileForReplaying("default", _game, "Stage"));
        Assert.Equal(legacy, _reader.GetScriptFileForReplaying("old", _game, "Stage"));
        Assert.Equal(bundled, _reader.GetScriptFileForReplaying("missing", _game, "Stage"));

        _profiles.Create("甲!");
        Assert.Null(_profiles.Selected);
        _profiles.Select("甲!");
        var selection = File.ReadAllBytes(Path.Combine(_root, "profiles", "active-profile.json"));
        Assert.Equal((byte)'{', selection[0]);
        using var json = JsonDocument.Parse(selection);
        Assert.Equal("甲!", json.RootElement.GetProperty("name").GetString());
        Assert.Equal(bundled, _reader.GetScriptFileForReplaying("old", _game, "Stage"));
        Assert.Equal(bundled, _profiles.Open(bundled).SourcePath);
        Assert.Equal(legacy, _reader.GetScriptFileForReplaying("old", _game, "Stage", false));

        var named = _profiles.Open(bundled);
        _profiles.Select("personal");
        await _profiles.SaveAsync(named, "named");
        Assert.Equal("named", File.ReadAllText(Stage("甲!")));
        Assert.Equal(personal, _reader.GetScriptFileForReplaying("old", _game, "Stage"));
        _profiles.Select("甲!");
        Assert.Equal(Stage("甲!"), _reader.GetScriptFileForReplaying("default", _game, "Stage"));
        Assert.Equal("personal", File.ReadAllText(current.SavePath));
        Assert.Equal("bundled", File.ReadAllText(bundled));
    }

    [Fact]
    public async Task ProfileSwitchReloadsMatchingStageAndRollsBackOnFailure()
    {
        var bundled = Stage("default", "default");
        var personal = Stage("personal", "mine");
        _profiles.Create("driver");
        var text = File.ReadAllText(personal);
        Task<string> Read() => Task.FromResult(text);
        Task Show(string value) { text = value; return Task.CompletedTask; }
        var file = await _profiles.ActivateAsync("driver", _profiles.Open(bundled), Read, Show);
        Assert.Equal("default", text);
        Assert.Equal("driver", _profiles.Active);
        Assert.Equal(Stage("driver"), file!.SavePath);
        Assert.False(File.Exists(file.SavePath));

        await Assert.ThrowsAsync<IOException>(() => _profiles.ActivateAsync("missing", file, Read, Show));
        Assert.Equal("default", text);
        Assert.Equal("driver", _profiles.Active);
        Assert.NotNull(await _profiles.ActivateAsync("personal", file, Read, Show));
        Assert.Equal("mine", text);

        var customOnly = Stage("personal", "custom", "unique");
        Assert.Null(await _profiles.ActivateAsync("driver", _profiles.Open(customOnly), Read, Show));
        Assert.Equal("driver", _profiles.Active);
        Assert.Equal("custom", File.ReadAllText(customOnly));
    }

    [Fact]
    public async Task NonDefaultPathsAndUnrelatedProjectsRemainExplicit()
    {
        var bundled = Stage("default", "official");
        Stage("personal", "mine");
        var other = Path.Combine(_root, "project", "profiles", "default", _game.Name, "Stage.pacenote");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, "outside");
        var custom = Stage("custom", "custom");
        foreach (var path in new[] { other, custom })
        {
            var file = _profiles.Open(path);
            Assert.Equal(path, file.SourcePath);
            Assert.Equal(path, file.SavePath);
            await _profiles.SaveAsync(file, "updated");
            Assert.Equal("updated", File.ReadAllText(path));
        }
        Assert.Equal("official", File.ReadAllText(bundled));
        Assert.Equal("mine", File.ReadAllText(Stage("personal")));
    }

    [Fact]
    public void StartupRestoresLegacySelectionByNameWithoutChangingAnExplicitChoice()
    {
        var bundled = Stage("default", "original");
        var legacy = Stage("custom", "legacy");
        var catalog = new ProfileCatalogService(_paths);
        var directories = catalog.GetProfileDirectories().ToList();
        var oldIndex = directories.FindIndex(path => Path.GetFileName(path) == "custom");
        catalog.RestoreScriptProfile(directories, -1);
        catalog.RestoreScriptProfile(directories, directories.Count);
        catalog.RestoreScriptProfile(directories, directories.FindIndex(path => Path.GetFileName(path) == "default"));
        Assert.Null(_profiles.Selected);

        catalog.RestoreScriptProfile(directories, oldIndex);
        Assert.Equal("custom", _profiles.Active);
        Assert.Equal(legacy, _profiles.Open(bundled).SourcePath);
        Assert.Equal(legacy, _reader.GetScriptFileForReplaying("default", _game, "Stage"));

        _profiles.Select("personal");
        catalog.RestoreScriptProfile(directories, oldIndex);
        Assert.Equal("personal", _profiles.Selected);
        Assert.Equal(bundled, _reader.GetScriptFileForReplaying("custom", _game, "Stage"));
    }

    [Fact]
    public void ManagedProfilesDoNotRenumberLegacyRecordingProfiles()
    {
        Stage("default", "stock");
        Stage("custom", "legacy");
        var catalog = new ProfileCatalogService(_paths);
        var before = catalog.GetProfileDirectories();
        Stage("personal", "personal");
        _profiles.Create("AAA");
        Directory.CreateDirectory(Path.Combine(_root, "profiles", ".ztmz-import-pending"));
        Assert.Equal(before, catalog.GetProfileDirectories());
        Assert.Equal(["personal", "AAA", "custom"], _profiles.Names());
        Assert.Throws<IOException>(() => _profiles.Create("aaa"));
        Assert.Throws<IOException>(() => _profiles.Create("personal"));
    }

    [Theory]
    [InlineData("Default")]
    [InlineData("..")]
    [InlineData("../other")]
    [InlineData("name.")]
    [InlineData(" aux")]
    [InlineData("com9.txt")]
    [InlineData("NUL")]
    [InlineData("A:B")]
    [InlineData("active-profile.json")]
    [InlineData(".ztmz-import-staging")]
    public void InvalidNamesNeverReachTheFilesystem(string name)
    {
        Assert.Throws<IOException>(() => _profiles.Create(name));
        Assert.Throws<IOException>(() => _profiles.Select(name));
        Assert.False(Directory.Exists(Path.Combine(_root, "profiles")));
    }

    [Fact]
    public async Task LinkedOverrideCannotRedirectScriptWrites()
    {
        var bundled = Stage("default", "bundled");
        var file = _profiles.Open(bundled);
        var link = _profiles.Folder("personal");
        var outside = Directory.CreateDirectory(Path.Combine(_root, "outside"));
        try { Directory.CreateSymbolicLink(link, outside.FullName); }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows()) { return; }
        catch (IOException) when (OperatingSystem.IsWindows()) { return; }
        try
        {
            await Assert.ThrowsAsync<IOException>(() => _profiles.SaveAsync(file, "unsafe"));
            Assert.Throws<IOException>(() => _profiles.Open(bundled));
            Assert.Equal(bundled, _reader.GetScriptFileForReplaying("default", _game, "Stage"));
            Assert.Empty(outside.EnumerateFileSystemInfos());
        }
        finally { Directory.Delete(link); }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
