using System.Collections.Concurrent;
using System.Reflection;
using System.Net;
using System.Net.Http;
using NAudio.Wave;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;
using ScriptResource = ZTMZ.PacenoteTool.Base.Script.ScriptResource;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;

namespace ZTMZ.PacenoteTool.Tests.Base;

[CollectionDefinition("CoDriverPackageFiles", DisableParallelization = true)]
public sealed class CoDriverPackageFilesCollection;

[Collection("CoDriverPackageFiles")]
public sealed class CoDriverPackageFilesTest
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DetailsExposePlayableFilesWithEitherPreloadSetting(bool preload)
    {
        using var fixture = new PackageFixture(preload);
        await ScriptResource.Instance.LoadData();
        var resource = ScriptResource.Instance;
        var direct = fixture.WriteAudio("1_left.wav");
        var first = fixture.WriteAudio("1_right/first.wav");
        var second = fixture.WriteAudio("1_right/second.wav");
        var alias = resource.FilenameDict.First(item => item.Value.Count > 1 &&
            !item.Value.Contains("1_left") && !item.Value.Contains("1_right") && !item.Value.Contains("2_left"));
        var aliasFile = fixture.WriteAudio(alias.Value.Last() + ".wav");

        var package = await CoDriverPackage.Load(fixture.PackageDirectory);

        // Both desktop detail pages consume this index, including when playback is cached.
        Assert.Equal(direct, Assert.Single(package.id2tokensPath[resource.FilenameToIdDict["1_left"]]));
        Assert.Equal(new[] { first, second }.Order(),
            package.id2tokensPath[resource.FilenameToIdDict["1_right"]].Order());
        Assert.Contains(aliasFile, package.id2tokensPath[alias.Key]);
        Assert.False(package.id2tokensPath.ContainsKey(resource.FilenameToIdDict["2_left"]));

        if (preload)
        {
            Assert.False(Assert.Single(package.id2tokens[resource.FilenameToIdDict["1_left"]]).IsEmpty);
            Assert.Equal(2, package.id2tokens[resource.FilenameToIdDict["1_right"]].Count);
        }
        else
        {
            Assert.Empty(package.id2tokens);
        }

        var buildDetails = typeof(VoicePackagePageVM).GetMethod("BuildDataContent",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var rows = Assert.IsType<List<object>>(buildDetails.Invoke(null, [package]));
        var row = rows.Single(item => (string)Property(item, "Token") == "1_right");
        Assert.Equal(2, Property(row, "FilesCount"));
        var previews = Assert.IsType<VoicePackagePageVM.PreviewFile[]>(Property(row, "Files"));
        Assert.Equal(new[] { (1, first), (2, second) }, previews.Select(file => (file.Index, file.FilePath)));
        Assert.All(previews, file => Assert.False(new AutoResampledCachedSound(file.FilePath).IsEmpty));
        var missing = rows.Single(item => (string)Property(item, "Token") == "2_left");
        Assert.Equal(0, Property(missing, "FilesCount"));
        Assert.Empty(Assert.IsType<VoicePackagePageVM.PreviewFile[]>(Property(missing, "Files")));

        // Reloading after replacing package contents must not keep obsolete preview paths.
        File.Delete(second);
        var replacement = fixture.WriteAudio("1_right/replacement.wav");
        var reloaded = await CoDriverPackage.Load(fixture.PackageDirectory);
        Assert.Equal(new[] { first, replacement }.Order(),
            reloaded.id2tokensPath[resource.FilenameToIdDict["1_right"]].Order());
        Assert.Equal(new[] { (1, first), (2, replacement) },
            VoicePackagePageVM.GetPreviewFiles(reloaded, resource.FilenameToIdDict["1_right"])
                .Select(file => (file.Index, file.FilePath)));
    }

    [Fact]
    public void UnrelatedOrDamagedRecordingsDoNotBlockTheRestOfTheStage()
    {
        using var fixture = new PackageFixture(preload: false);
        fixture.WriteAudio("-5.wav");
        fixture.WriteAudio("200.wav");
        fixture.WriteAudio("sample.wav");
        File.WriteAllText(Path.Combine(fixture.PackageDirectory, "100.wav"), "invalid audio");
        var notes = ProfileManager.ReadRecordedCalls(fixture.PackageDirectory);
        Assert.Equal(new[] { -5, 200 }, notes.Select(note => note.Distance).Order());
    }

    [Fact]
    public async Task PreloadKeepsWorkingTakesAndExcludesUnreadableFilesFromBothIndexes()
    {
        using var fixture = new PackageFixture(preload: true);
        await ScriptResource.Instance.LoadData();
        var ids = ScriptResource.Instance.FilenameToIdDict;
        var valid = fixture.WriteAudio("1_left/good.wav");
        File.WriteAllText(Path.Combine(fixture.PackageDirectory, "1_left", "broken.wav"), "invalid audio");
        File.WriteAllText(Path.Combine(fixture.PackageDirectory, "1_right.wav"), "invalid audio");

        var package = await CoDriverPackage.Load(fixture.PackageDirectory);

        Assert.Equal(valid, Assert.Single(package.tokensPath["1_left"]));
        Assert.Equal(valid, Assert.Single(package.id2tokensPath[ids["1_left"]]));
        var clip = Assert.Single(package.tokens["1_left"]);
        Assert.False(clip.IsEmpty);
        Assert.Same(clip, Assert.Single(package.id2tokens[ids["1_left"]]));
        Assert.False(package.tokensPath.ContainsKey("1_right"));
        Assert.False(package.tokens.ContainsKey("1_right"));
        Assert.False(package.id2tokensPath.ContainsKey(ids["1_right"]));
        Assert.False(package.id2tokens.ContainsKey(ids["1_right"]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnDemandLookupSkipsBrokenTakesAndRetriesAfterRefresh(bool enablePreloadLater)
    {
        using var fixture = new PackageFixture(preload: false);
        await ScriptResource.Instance.LoadData();
        var broken = fixture.WriteAudio("1_left/first.wav");
        File.WriteAllText(broken, "invalid audio");
        var package = await CoDriverPackage.Load(fixture.PackageDirectory);
        var cache = new ConcurrentDictionary<string, Lazy<AutoResampledCachedSound>>();
        var id = ScriptResource.Instance.FilenameToIdDict["1_left"];
        AutoResampledCachedSound? Select() =>
            ProfileManager.SelectVoiceTake(id, enablePreloadLater, package.id2tokens, package.id2tokensPath, cache);

        Assert.Null(Select());
        Assert.True(cache[broken].Value.IsEmpty);
        var working = fixture.WriteAudio("1_left/second.wav");
        package.id2tokensPath[id].Add(working);
        Assert.False(Select()!.IsEmpty);
        Assert.Same(cache[working].Value, Select());

        fixture.WriteAudio("1_left/first.wav");
        File.Delete(working);
        cache.Clear();
        Assert.False(Select()!.IsEmpty);
        Assert.Same(cache[broken].Value, Select());
    }

    [Fact]
    public async Task PreloadRejectsAnEntirelyUnreadablePackButAllowsAnEmptyDraft()
    {
        using var fixture = new PackageFixture(preload: true);
        await ScriptResource.Instance.LoadData();
        Assert.Empty((await CoDriverPackage.Load(fixture.PackageDirectory)).tokensPath);
        File.WriteAllText(Path.Combine(fixture.PackageDirectory, "1_left.wav"), "invalid audio");

        await Assert.ThrowsAsync<InvalidDataException>(() => CoDriverPackage.Load(fixture.PackageDirectory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VoiceProjectPersistsAlternateTakesAndExportsPlayablePack(bool preload)
    {
        using var fixture = new PackageFixture(preload);
        await ScriptResource.Instance.LoadData();
        var store = new VoiceProjects(AppLevelVariables.Instance);
        var project = store.Create(new CoDriverPackageInfo { name = "作者测试", version = "1.0.0", language = "普通话", author = "测试" });
        Assert.False(ProfileManager.IsSelectable(await CoDriverPackage.Load(project.Info.Path), showLegacyDefault: true));
        var id = project.Info.id;
        Assert.True(Guid.TryParse(id, out _));
        var cue = project.Cues.First(c => c.Token == "1_left");
        var source = fixture.WriteAudio("any.wav");
        project.Add([(cue, source), (cue, source)]);
        Assert.Equal(2, cue.Takes.Count);
        Assert.True(project.Info.integrity_simple > 0);
        Assert.True(cue.Matches("1_left", 1, false));
        Assert.False(cue.Matches("", 0, true));
        var (matches, skipped) = project.Match(["1_left.ogg", "unmatched.wav"]);
        Assert.Single(matches);
        Assert.Single(skipped);
        project.Add([(cue, source)], cue.Takes[0]);
        Assert.Equal(2, cue.Takes.Count);
        project.Remove(cue.Takes[0]);
        Assert.Single(cue.Takes);
        File.Copy(source, Path.Combine(project.Info.Path, "1_left.wav"));
        var edited = VoiceProjects.Read(project.Info.Path);
        edited.version = "1.1.0";
        project.Save(edited);
        var reopened = store.Open(store.Directories().Single());
        Assert.Equal(id, reopened.Info.id);
        Assert.Equal("1.1.0", reopened.Info.version);
        Assert.Equal(2, reopened.Cues.Single(c => c.Id == cue.Id).Takes.Count);
        Assert.Contains(project.Info.Path, new ZTMZ.PacenoteTool.Core.ProfileCatalogService(AppLevelVariables.Instance).GetCoDriverDirectories());
        var player = await CoDriverPackage.Load(project.Info.Path);
        Assert.True(ProfileManager.IsSelectable(player, showLegacyDefault: false));
        Assert.Equal(2, player.id2tokensPath[cue.Id].Count);
        if (preload) Assert.Equal(2, player.id2tokens[cue.Id].Count);
        Assert.True(File.Exists(source));
        Assert.Throws<InvalidDataException>(() => store.Open(fixture.PackageDirectory));
        Assert.Throws<InvalidDataException>(() => store.Create(new CoDriverPackageInfo { name = "../unsafe", version = "1.0", language = "en" }));
        var copy = store.Create(new CoDriverPackageInfo { name = "Copy", language = "English", version = "1.0" }, project.Info.Path);
        Assert.NotEqual(id, copy.Info.id);
        Assert.Equal(2, copy.Cues.Single(c => c.Id == cue.Id).Takes.Count);
        File.WriteAllText(Path.Combine(project.Info.Path, "private.txt"), "draft notes");
        var archive = Path.Combine(fixture.GetConfiguredDataRoot(), "test.zpak");
        await reopened.ExportAsync(archive);
        var imported = await CoDriverPackage.Import(archive, Path.Combine(fixture.GetConfiguredDataRoot(), "other"));
        Assert.False(File.Exists(Path.Combine(project.Info.Path, "使用声明.txt")));
        Assert.False(File.Exists(Path.Combine(imported.Info.Path, "private.txt")));
        AssertUsageNotice(imported.Info.Path);
        Assert.Equal("测试", imported.Info.author);
        Assert.Equal(id, imported.Info.id);
        Assert.Equal(2, imported.id2tokensPath[cue.Id].Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid audio")]
    public async Task UnusableProjectCannotOverwriteAnExistingExport(string? contents)
    {
        using var fixture = new PackageFixture(false);
        await ScriptResource.Instance.LoadData();
        var store = new VoiceProjects(AppLevelVariables.Instance);
        var project = store.Create(new CoDriverPackageInfo { name = "Draft", version = "1.0", language = "en" });
        if (contents != null) File.WriteAllText(Path.Combine(project.Info.Path, "1_left.wav"), contents);
        var archive = Path.Combine(fixture.GetConfiguredDataRoot(), "existing.zpak");
        File.WriteAllText(archive, "previous export");

        await Assert.ThrowsAsync<InvalidDataException>(() => project.ExportAsync(archive));

        Assert.Equal("previous export", File.ReadAllText(archive));
    }

    [Fact]
    public async Task InstalledExportChecksDiskBeforeOverwritingAPlayableArchive()
    {
        using var fixture = new PackageFixture(true);
        await ScriptResource.Instance.LoadData();
        var source = fixture.WriteAudio("1_left.wav");
        var package = await CoDriverPackage.Load(fixture.PackageDirectory);
        var catalog = new CoDriverPackageCatalogService(AppLevelVariables.Instance);
        var archive = Path.Combine(fixture.GetConfiguredDataRoot(), "installed.zpak");
        await catalog.ExportAsync(package, archive);
        var previous = File.ReadAllBytes(archive);
        Assert.False(File.Exists(Path.Combine(fixture.PackageDirectory, "使用声明.txt")));
        var imported = await CoDriverPackage.Import(archive, Path.Combine(fixture.GetConfiguredDataRoot(), "other"));
        AssertUsageNotice(imported.Info.Path);
        Assert.Single(imported.tokensPath);

        File.Delete(source);
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.ExportAsync(package, archive));

        Assert.Equal(previous, File.ReadAllBytes(archive));
    }

    [Fact]
    public async Task ReexportPreservesAnAuthorsExistingNotice()
    {
        using var fixture = new PackageFixture(false);
        await ScriptResource.Instance.LoadData();
        fixture.WriteAudio("1_left.wav");
        var source = Path.Combine(fixture.PackageDirectory, "使用声明.txt");
        File.WriteAllText(source, "Author's usage terms");
        var package = await CoDriverPackage.Load(fixture.PackageDirectory);
        var archive = Path.Combine(fixture.GetConfiguredDataRoot(), "reexport.zpak");
        await package.Export(archive);

        var imported = await CoDriverPackage.Import(archive, Path.Combine(fixture.GetConfiguredDataRoot(), "other"));
        Assert.Equal("Author's usage terms", File.ReadAllText(Path.Combine(imported.Info.Path, "使用声明.txt")));
        Assert.Equal("Author's usage terms", File.ReadAllText(source));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProjectExportKeepsTheAuthorsNoticeWhenCopiedOrMoved(bool copy)
    {
        using var fixture = new PackageFixture(false);
        await ScriptResource.Instance.LoadData();
        fixture.WriteAudio("1_left.wav");
        var store = new VoiceProjects(AppLevelVariables.Instance);
        var source = fixture.PackageDirectory;
        File.WriteAllText(Path.Combine(source, "info.json"),
            """{"id":"published","name":"Recorded","language":"en","version":"1.0"}""");
        File.WriteAllText(Path.Combine(source, "使用声明.txt"), "Author's usage terms");
        File.WriteAllText(Path.Combine(source, "notes.txt"), "Private project notes");
        var project = copy
            ? store.Create(new CoDriverPackageInfo { name = "Copy", version = "1.0", language = "en" }, source)
            : store.ConvertInstalled(source);
        var archive = Path.Combine(fixture.GetConfiguredDataRoot(), "project.zpak");
        await project.ExportAsync(archive);
        var imported = await CoDriverPackage.Import(archive, Path.Combine(fixture.GetConfiguredDataRoot(), "other"));
        Assert.Equal("Author's usage terms", File.ReadAllText(Path.Combine(imported.Info.Path, "使用声明.txt")));
        Assert.False(File.Exists(Path.Combine(imported.Info.Path, "notes.txt")));
    }

    private static void AssertUsageNotice(string directory)
    {
        var text = File.ReadAllText(Path.Combine(directory, "使用声明.txt"));
        Assert.Contains("未经语音包作者明确授权", text);
        Assert.Contains("AI 模型训练、声音克隆", text);
        Assert.Contains("Without the author’s explicit permission", text);
    }

    [Fact]
    public async Task CustomRecordingSurvivesExportAndImport()
    {
        using var fixture = new PackageFixture(false);
        await ScriptResource.Instance.LoadData();
        var store = new VoiceProjects(AppLevelVariables.Instance);
        var project = store.Create(new CoDriverPackageInfo { name = "Custom", version = "1.0", language = "en" });
        var source = fixture.WriteAudio("my_custom_call.wav");
        File.Copy(source, Path.Combine(project.Info.Path, "my_custom_call.wav"));
        var archive = Path.Combine(fixture.GetConfiguredDataRoot(), "custom.zpak");

        await project.ExportAsync(archive);
        var imported = await CoDriverPackage.Import(archive, Path.Combine(fixture.GetConfiguredDataRoot(), "other"));

        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(Assert.Single(imported.tokensPath["my_custom_call"])));
    }

    [Fact]
    public async Task ConvertInstalledKeepsIdAndDoesNotModifySourceOnCollision()
    {
        using var fixture = new PackageFixture(false);
        await ScriptResource.Instance.LoadData();
        var store = new VoiceProjects(AppLevelVariables.Instance);
        var path = Path.Combine(fixture.PackageDirectory, "info.json");
        File.WriteAllText(path, """{"id":"published","name":"Recorded","language":"en","version":"1.0","extra":42}""");
        var project = store.ConvertInstalled(fixture.PackageDirectory);
        Assert.Equal("published", project.Info.id);
        project.Sync();
        Assert.Contains("extra", File.ReadAllText(Path.Combine(project.Info.Path, "info.json")));
        Assert.False(Directory.Exists(fixture.PackageDirectory));
        Directory.CreateDirectory(fixture.PackageDirectory);
        File.WriteAllText(path, """{"id":"other"}""");
        Assert.Throws<IOException>(() => store.ConvertInstalled(fixture.PackageDirectory));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void UninstallRequiresAManagedDirectChildWithMatchingMetadata()
    {
        using var fixture = new PackageFixture(false);
        using var client = new HttpClient();
        var service = new CoDriverPackageUpdateService(client, new TemporaryFileDownloadService(client),
            new CoDriverPackageCatalogService(AppLevelVariables.Instance));
        var root = fixture.GetConfiguredDataRoot();
        var managed = Path.GetDirectoryName(fixture.PackageDirectory)!;
        foreach (var path in new[]
        {
            managed, Path.Combine(root, "external", "pack"), Path.Combine(root, VoiceProjects.Folder, "mine"),
            Path.Combine(managed, "default"), Path.Combine(managed, "Serena-Mandarin-review"),
            Path.Combine(fixture.PackageDirectory, "nested")
        })
        {
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "info.json"), """{"id":"pack"}""");
            Assert.False(service.CanUninstall(path, "pack"));
        }
        var metadata = Path.Combine(fixture.PackageDirectory, "info.json");
        Assert.False(service.CanUninstall(fixture.PackageDirectory, "pack"));
        File.WriteAllText(metadata, "{");
        Assert.False(service.CanUninstall(fixture.PackageDirectory, "pack"));
        foreach (var id in new[] { "", ProfileManager.DEFAULT_CODRIVER_PACKAGE_ID, ProfileManager.LEGACY_CODRIVER_PACKAGE_ID })
        {
            File.WriteAllText(metadata, $$"""{"id":"{{id}}"}""");
            Assert.False(service.CanUninstall(fixture.PackageDirectory, id));
        }
        File.WriteAllText(metadata, """{"id":"pack"}""");
        Assert.False(service.CanUninstall(fixture.PackageDirectory, "different"));
        Assert.True(service.CanUninstall(fixture.PackageDirectory, "PACK"));
    }

    [Theory]
    [InlineData("remove")]
    [InlineData("selected")]
    [InlineData("stale-id")]
    [InlineData("stale-version")]
    [InlineData("stale-confirmation")]
    [InlineData("linked-content")]
    [InlineData("refresh-failure")]
    [InlineData("cancelled")]
    public async Task UninstallRefreshesPlaybackAndPendingUpdatesOnlyOnSuccess(string scenario)
    {
        using var fixture = new PackageFixture(false);
        await ScriptResource.Instance.LoadData();
        var target = fixture.PackageDirectory;
        var clip = fixture.WriteAudio("1_left.wav");
        var other = fixture.WriteAudio("../other/2_right.wav");
        var metadata = Path.Combine(target, "info.json");
        File.WriteAllText(metadata, """{"id":"pack","version":"1.0"}""");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(other)!, "info.json"), """{"id":"keep","version":"1.0"}""");
        using var client = new HttpClient();
        var service = new CoDriverPackageUpdateService(client, new TemporaryFileDownloadService(client),
            new CoDriverPackageCatalogService(AppLevelVariables.Instance));
        var pending = new CoDriverPackageUpdateStatus(new() { id = "PACK", version = "2.0" }, true, false, target, "1.0");
        service.Notifications.Replace([pending], 0);
        using var tool = new ZTMZPacenoteTool();
        var manager = await Task.Run(() => new ProfileManager(UnavailableAudioPlaybackEngineFactory.Instance));
        tool.InitializeAudioDevices(manager, []);
        tool.CoDriverPackages.AddRange(manager.GetSelectableCoDrivers());
        var selected = scenario == "selected" ? target : Path.GetDirectoryName(other)!;
        manager.CurrentCoDriverSoundPackagePath = selected;
        Config.Instance.UI_SelectedAudioPackageIdentity = CoDriverSelectionIdentity.Create(manager.CurrentCoDriverSoundPackageInfo);
        Config.Instance.UI_SelectedAudioPackage = tool.CoDriverPackages.FindIndex(p => p.Info.Path == selected);
        Assert.True(service.CanUninstall(target, "pack"));

        if (scenario == "stale-id") File.WriteAllText(metadata, """{"id":"replacement","version":"1.0"}""");
        if (scenario == "stale-version") File.WriteAllText(metadata, """{"id":"pack","version":"2.0"}""");
        if (scenario == "linked-content")
        {
            try { Directory.CreateSymbolicLink(Path.Combine(target, "nested"), Path.GetDirectoryName(other)!); }
            catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows()) { return; }
            catch (IOException e) when (OperatingSystem.IsWindows() && (e.HResult & 0xffff) == 1314) { return; }
        }
        if (scenario == "refresh-failure")
        {
            void FailOnce()
            {
                tool.onCodriversRefreshed -= FailOnce;
                throw new IOException("Simulated refresh failure");
            }
            tool.onCodriversRefreshed += FailOnce;
        }
        Task Remove() => service.UninstallAsync(target, "pack", tool, new CancellationToken(scenario == "cancelled"),
            expectedVersion: scenario == "stale-confirmation" ? "0.9" : "1.0");
        switch (scenario)
        {
            case "remove":
                await Remove();
                service.Notifications.Replace([pending], 0);
                Assert.False(Directory.Exists(target));
                Assert.Single(tool.CoDriverPackages);
                Assert.False(manager.CoDriverPackages.ContainsKey(target));
                Assert.Equal(0, service.Notifications.Count);
                break;
            case "selected": await Assert.ThrowsAsync<CoDriverInUseException>(Remove); break;
            case "cancelled": await Assert.ThrowsAnyAsync<OperationCanceledException>(Remove); break;
            case "refresh-failure": await Assert.ThrowsAsync<IOException>(Remove); break;
            default: await Assert.ThrowsAsync<InvalidDataException>(Remove); break;
        }
        if (scenario != "remove")
        {
            Assert.True(File.Exists(clip));
            Assert.Equal(1, service.Notifications.Count);
            Assert.Contains(tool.CoDriverPackages, p => p.Info.Path == target);
        }
        Assert.True(File.Exists(other));
        Assert.Equal(selected, manager.CurrentCoDriverSoundPackagePath);
        Assert.Empty(Directory.GetDirectories(fixture.GetConfiguredDataRoot(), ".uninstall-*"));
    }

    [Fact]
    public async Task MetadataFailureRollsBackAddingReplacingAndRemoving()
    {
        using var fixture = new PackageFixture(false);
        await ScriptResource.Instance.LoadData();
        var store = new VoiceProjects(AppLevelVariables.Instance);
        var project = store.Create(new CoDriverPackageInfo { name = "Restore", version = "1.0", language = "en" });
        var cue = project.Cues.First(c => c.Token == "1_left");
        var source = fixture.WriteAudio("first.wav");
        project.Add([(cue, source)]);
        var original = Assert.Single(cue.Takes);
        var bytes = File.ReadAllBytes(original.Path);
        var metadata = Path.Combine(project.Info.Path, "info.json");
        File.WriteAllText(metadata, "{");
        var next = fixture.WriteAudio("second.wav");
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => project.Add([(cue, next)]));
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => project.Add([(cue, next)], original));
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => project.Remove(original));
        Assert.Equal(original, Assert.Single(cue.Takes));
        Assert.Equal(bytes, File.ReadAllBytes(original.Path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(original.Path)!));
        Assert.Equal("{", File.ReadAllText(metadata));
        var catalog = new ZTMZ.PacenoteTool.Core.ProfileCatalogService(AppLevelVariables.Instance);
        Assert.Equal(fixture.PackageDirectory, Assert.Single(await catalog.LoadCoDriversAsync()).Key);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("zero")]
    [InlineData("corrupt")]
    [InlineData("wrong-id")]
    [InlineData("stale")]
    [InlineData("collision")]
    [InlineData("cancelled")]
    [InlineData("renamed")]
    [InlineData("converted")]
    [InlineData("newer-local")]
    [InlineData("valid")]
    public async Task OnlineReplacementValidatesBeforeChangingInstalledFiles(string scenario)
    {
        using var fixture = new PackageFixture(false);
        await ScriptResource.Instance.LoadData();
        var original = fixture.WriteAudio("1_left.wav");
        var installedId = scenario == "collision" ? "unrelated" : "selected";
        var metadata = Path.Combine(fixture.PackageDirectory, "info.json");
        var installedVersion = scenario == "newer-local" ? "3.0" : "1.0";
        File.WriteAllText(metadata, $$"""{"id":"{{installedId}}","version":"{{installedVersion}}"}""");
        var root = fixture.GetConfiguredDataRoot();
        var folder = scenario is "renamed" or "newer-local" or "converted" ? "renamed" : "test";
        var incoming = Directory.CreateDirectory(Path.Combine(root, "incoming", folder)).FullName;
        var id = scenario == "wrong-id" ? "other" : "selected";
        var version = scenario == "stale" ? "1.0" : "2.0";
        File.WriteAllText(Path.Combine(incoming, "info.json"),
            $$"""{"id":"{{id}}","version":"{{version}}","name":"Voice","language":"en"}""");
        var sample = Path.Combine(incoming, "2_left.wav");
        if (scenario == "zero") File.WriteAllBytes(sample, []);
        else if (scenario == "corrupt") File.WriteAllText(sample, "incomplete audio");
        else if (scenario != "empty") File.Copy(original, sample);
        var archive = Path.Combine(root, "download.zpak");
        await CreateExternalArchive(incoming, archive);
        using var http = new HttpClient(new ArchiveHandler(File.ReadAllBytes(archive)));
        var service = new CoDriverPackageUpdateService(http, new TemporaryFileDownloadService(http),
            new CoDriverPackageCatalogService(AppLevelVariables.Instance));
        using var cancellation = new CancellationTokenSource();
        var existing = scenario == "collision" ? "" : fixture.PackageDirectory;
        if (scenario == "converted")
        {
            var project = new VoiceProjects(AppLevelVariables.Instance).ConvertInstalled(existing);
            original = Path.Combine(project.Info.Path, "1_left.wav");
        }
        var install = service.DownloadAndInstallAsync("https://packages/test", existing, "selected", "2.0",
            scenario == "cancelled" ? new CancelInstallation(cancellation) : null, cancellation.Token);
        if (scenario is "valid" or "renamed")
        {
            Assert.Equal("selected", (await install).Info.id);
            Assert.True(File.Exists(Path.Combine(fixture.PackageDirectory, "2_left.wav")));
            Assert.False(File.Exists(original));
        }
        else
        {
            if (scenario == "cancelled") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => install);
            else await Assert.ThrowsAsync<InvalidDataException>(() => install);
            Assert.True(File.Exists(original));
            if (scenario == "converted") Assert.False(Directory.Exists(existing));
            var retained = VoiceProjects.Read(Path.GetDirectoryName(original)!);
            Assert.Equal(installedId, retained.id);
            Assert.Equal(installedVersion, retained.version);
        }
        Assert.False(Directory.Exists(Path.Combine(root, "codrivers", "renamed")));
        Assert.Empty(Directory.GetDirectories(root, ".import-*"));
    }

    private sealed class ArchiveHandler(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }

    private sealed class CancelInstallation(CancellationTokenSource source) : IProgress<CoDriverPackageUpdateProgress>
    {
        public void Report(CoDriverPackageUpdateProgress progress)
        {
            if (progress.Phase == CoDriverPackageUpdatePhase.Installing) source.Cancel();
        }
    }

    [Fact]
    public async Task BadImportKeepsBothExistingDirectoriesAndGoodImportReplacesThem()
    {
        using var fixture = new PackageFixture(false);
        await ScriptResource.Instance.LoadData();
        var original = fixture.WriteAudio("1_left.wav");
        var other = fixture.WriteAudio("../old/1_right.wav");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(other)!, "info.json"), """{"id":"updated"}""");
        var root = fixture.GetConfiguredDataRoot();
        var source = Directory.CreateDirectory(Path.Combine(root, "incoming", "test")).FullName;
        var metadata = Path.Combine(source, "info.json");
        File.WriteAllText(metadata, "{");
        var pack = new CoDriverPackage { Info = new CoDriverPackageInfo { Path = source } };
        var archive = Path.Combine(root, "bad.zpak");
        await CreateExternalArchive(source, archive);
        var catalog = new ZTMZ.PacenoteTool.Core.CoDriverPackageCatalogService(AppLevelVariables.Instance);
        await Assert.ThrowsAsync<InvalidDataException>(() => catalog.ImportAsync(archive, Path.GetDirectoryName(other)));
        Assert.True(File.Exists(original));
        Assert.True(File.Exists(other));

        File.WriteAllText(metadata, """{"id":"updated","name":"valid","language":"en","version":"2.0"}""");
        File.Copy(original, Path.Combine(source, "2_left.wav"));
        await pack.Export(archive);
        var installed = await catalog.ImportAsync(archive, Path.GetDirectoryName(other));
        Assert.Equal("updated", installed.Info.id);
        Assert.True(File.Exists(Assert.Single(installed.tokensPath["2_left"])));
        Assert.False(File.Exists(original));
        Assert.False(File.Exists(other));
        Assert.Empty(Directory.GetDirectories(root, ".import-*"));

        var unrelated = fixture.WriteAudio("../another/1_left.wav");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(unrelated)!, "info.json"), """{"id":"different"}""");
        await catalog.ImportAsync(archive, Path.GetDirectoryName(unrelated));
        Assert.True(File.Exists(unrelated));
        await Assert.ThrowsAsync<IOException>(() => installed.Export(Path.Combine(installed.Info.Path, "inside.zpak")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IndexCombinesFlatAndNestedTakesWithoutMixingAliasFiles(bool preload)
    {
        using var fixture = new PackageFixture(preload);
        await ScriptResource.Instance.LoadData();
        var a = fixture.WriteAudio("and.wav");
        var b = fixture.WriteAudio("detail_and/other.WAV");
        var c = fixture.WriteAudio("and/third.wav");
        var package = await CoDriverPackage.Load(fixture.PackageDirectory);
        Assert.Equal(new[] { a, b, c }.Order(), package.id2tokensPath[Constants.PACENOTE_AND].Order());
        Assert.Equal(new[] { a, c }.Order(), package.tokensPath["and"].Order());
        Assert.Equal(b, Assert.Single(package.tokensPath["detail_and"]));
        if (preload) Assert.Equal(3, package.id2tokens[Constants.PACENOTE_AND].Count);
    }

    // Third-party archives can contain drafts or broken audio that our own exporter rejects.
    private static Task CreateExternalArchive(string directory, string archive) =>
        new SharpSevenZip.SharpSevenZipCompressor { PreserveDirectoryRoot = true }
            .CompressDirectoryAsync(directory, archive);

    private static object Property(object target, string name) =>
        target.GetType().GetProperty(name)!.GetValue(target)!;

    private sealed class PackageFixture : IDisposable, IConfigurationLocation
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "ztmz-package-files-" + Guid.NewGuid());
        private readonly List<(FieldInfo Field, object? Previous)> singletons = [];
        private readonly IList<string> previousAudioTypes;
        private readonly string previousConfigPath = Config.USER_CONFIG_FILE;
        public string PackageDirectory => Path.Combine(root, "codrivers", "test");

        public PackageFixture(bool preload)
        {
            Directory.CreateDirectory(PackageDirectory);
            var repository = new DirectoryInfo(AppContext.BaseDirectory);
            while (repository != null && !File.Exists(Path.Combine(repository.FullName,
                       "src", "ZTMZ.PacenoteTool.Base", "data.zdb")))
                repository = repository.Parent;
            Assert.NotNull(repository);
            File.Copy(Path.Combine(repository.FullName, "src", "ZTMZ.PacenoteTool.Base", "data.zdb"),
                Path.Combine(root, "data.zdb"));
            // Keep the real database/configuration and any previously initialized singletons untouched.
            ReplaceSingleton(typeof(Config), Activator.CreateInstance(typeof(Config), nonPublic: true));
            ReplaceSingleton(typeof(AppLevelVariables), new AppLevelVariables(this));
            Config.USER_CONFIG_FILE = Path.Combine(root, "userconfig.json");
            ReplaceSingleton(typeof(ScriptResource), null);
            Config.Instance.PreloadSounds = preload;
            Config.Instance.SupportedAudioTypes = ["*.wav", "*.ogg", "*.mp3"];
            previousAudioTypes = Constants.SupportedAudioTypes;
            Constants.SupportedAudioTypes = Config.Instance.SupportedAudioTypes;
        }

        public string WriteAudio(string relativePath)
        {
            var path = Path.GetFullPath(Path.Combine(PackageDirectory, relativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(44100, 2));
            writer.WriteSamples(Enumerable.Repeat(0.25f, 882).ToArray(), 0, 882);
            return path;
        }

        public string GetConfiguredDataRoot() => root;
        public void SetConfiguredDataRoot(string path) => throw new NotSupportedException();

        private void ReplaceSingleton(Type type, object? replacement)
        {
            var field = type.GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
            singletons.Add((field, field.GetValue(null)));
            field.SetValue(null, replacement);
        }

        public void Dispose()
        {
            var connection = ScriptResource.LoadedInstance?.Connection;
            connection?.Dispose();
            if (connection != null)
                Microsoft.Data.Sqlite.SqliteConnection.ClearPool(connection);
            foreach (var (field, previous) in singletons.AsEnumerable().Reverse())
                field.SetValue(null, previous);
            Constants.SupportedAudioTypes = previousAudioTypes;
            Config.USER_CONFIG_FILE = previousConfigPath;
            Directory.Delete(root, true);
        }
    }
}
