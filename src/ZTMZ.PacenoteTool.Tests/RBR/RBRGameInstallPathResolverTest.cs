using System;
using System.Collections.Generic;
using System.IO;
using Xunit;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.RBR;

namespace ZTMZ.PacenoteTool.Tests.RBR;

public class RBRGameInstallPathResolverTest
{
    [Theory]
    [InlineData("RichardBurnsRally_SSE.exe")]
    [InlineData("RichardBurnsRally.exe")]
    public void ConfiguredRbrExecutableResolvesItsPortableInstallationRoot(string executableName)
    {
        using var installation = new TemporaryRbrInstallation(executableName);
        var configuration = new RBRGameInstallationConfig { ExecutablePath = installation.ExecutablePath };

        var resolved = RBRGameInstallPathResolver.TryResolveRoot(
            configuration,
            out var rootDirectory,
            out var source);

        Assert.True(resolved);
        Assert.Equal(RBRInstallationPathSource.ConfiguredExecutable, source);
        Assert.True(string.Equals(installation.RootDirectory, rootDirectory, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("RichardBurnsRally_SSE.exe")]
    [InlineData("RSFLauncher.exe")]
    public void FreshInstallCanBeFoundDuringPlayAndAfterExitWithoutRegistry(string runningFile)
    {
        using var install = new TemporaryRbrInstallation("RichardBurnsRally_SSE.exe");
        File.WriteAllText(Path.Combine(install.RootDirectory, "RSFLauncher.exe"), "");
        var config = new RBRGameInstallationConfig();
        Assert.False(RBRGameInstallPathResolver.TryResolveRoot(config, _ => [], () => default, out _, out _));
        Assert.True(RBRGameInstallPathResolver.TryResolveRoot(config,
            name => name == runningFile ? [Path.Combine(install.RootDirectory, runningFile)] : [],
            () => default, out var root, out var source));
        Assert.Equal(install.RootDirectory, root);
        Assert.Equal(RBRInstallationPathSource.Detected, source);
        Assert.True(RBRGameInstallPathResolver.TryResolveRoot(config, _ => [], () => default, out var afterExit, out _));
        Assert.Equal(root, afterExit);
        Assert.Empty(config.ExecutablePath);
        Assert.DoesNotContain("DetectedRoot", System.Text.Json.JsonSerializer.Serialize(config));
    }

    [Fact]
    public void ActiveGameWinsOverAnotherLauncherAndAnExistingOldRegistryCopy()
    {
        using var old = new TemporaryRbrInstallation("RichardBurnsRally_SSE.exe");
        using var current = new TemporaryRbrInstallation("RichardBurnsRally_SSE.exe");
        var launcher = Path.Combine(old.RootDirectory, "RSFLauncher.exe");
        File.WriteAllText(launcher, "");
        Directory.CreateDirectory(Path.Combine(current.RootDirectory, "rsfdata"));
        File.WriteAllText(Path.Combine(current.RootDirectory, "rsfdata", "RallySimFans.hu.dll"), "");
        var config = new RBRGameInstallationConfig();
        IEnumerable<string> Running(string name) => name switch
        {
            "RichardBurnsRally_SSE.exe" => [current.ExecutablePath],
            "RSFLauncher.exe" => [launcher],
            _ => []
        };
        Assert.True(RBRGameInstallPathResolver.TryResolveRoot(config, Running, () => (old.RootDirectory, null),
            out var root, out var source));
        Assert.Equal(current.RootDirectory, root);
        Assert.Equal(RBRInstallationPathSource.Detected, source);
        Assert.True(RBRGameInstallPathResolver.TryResolveRoot(config, _ => [], () => (old.RootDirectory, null),
            out var afterExit, out _));
        Assert.Equal(current.RootDirectory, afterExit);
        config.ExecutablePath = launcher;
        Assert.True(RBRGameInstallPathResolver.TryResolveRoot(config, Running, () => default, out root, out source));
        Assert.Equal(old.RootDirectory, root);
        Assert.Equal(RBRInstallationPathSource.ConfiguredExecutable, source);
    }

    [Fact]
    public void RegistryCandidateAndLauncherMustHaveAGameExecutableBesideThem()
    {
        using var incomplete = new TemporaryRbrInstallation("RSFLauncher.exe");
        using var valid = new TemporaryRbrInstallation("RichardBurnsRally.exe");
        Assert.False(RBRGameInstallPathResolver.TryGetConfiguredRoot(incomplete.ExecutablePath, out _));
        Assert.False(RBRGameInstallPathResolver.TryResolveRoot(null, _ => [],
            () => (incomplete.RootDirectory, null), out _, out _));
        Assert.True(RBRGameInstallPathResolver.TryResolveRoot(null, _ => [],
            () => (incomplete.RootDirectory, valid.RootDirectory), out var root, out var source));
        Assert.Equal(valid.RootDirectory, root);
        Assert.Equal(RBRInstallationPathSource.Registry, source);
        Assert.True(RBRGameInstallPathResolver.TryResolveRoot(null, _ => [],
            () => (valid.RootDirectory, null), out root, out _));
        Assert.Equal(valid.RootDirectory, root);
    }

    [Fact]
    public void ConflictingActiveInstallationsDoNotFallBackToTheRegistry()
    {
        using var a = new TemporaryRbrInstallation("RichardBurnsRally_SSE.exe");
        using var b = new TemporaryRbrInstallation("RichardBurnsRally_SSE.exe");
        File.WriteAllText(Path.Combine(a.RootDirectory, "RallySimFans.ini"), "");
        File.WriteAllText(Path.Combine(b.RootDirectory, "RallySimFans.ini"), "");
        Assert.False(RBRGameInstallPathResolver.TryResolveRoot(null,
            name => name == "RichardBurnsRally_SSE.exe" ? [a.ExecutablePath, b.ExecutablePath] : [],
            () => (a.RootDirectory, null), out var root, out var source));
        Assert.Empty(root);
        Assert.Equal(RBRInstallationPathSource.None, source);
    }

    [Fact]
    public void UnrelatedExecutableIsNotAcceptedAsAnRbrInstallation()
    {
        using var installation = new TemporaryRbrInstallation("not-rbr.exe");

        var resolved = RBRGameInstallPathResolver.TryGetConfiguredRoot(
            installation.ExecutablePath,
            out _);

        Assert.False(resolved);
    }

    [Fact]
    public void PrerequisiteCheckUsesConfiguredPortableInstallationWithoutRegistry()
    {
        using var installation = new TemporaryRbrInstallation("RichardBurnsRally_SSE.exe");
        File.WriteAllText(Path.Combine(installation.RootDirectory, "RichardBurnsRally.ini"),
            "[NGP]\r\nudpTelemetry=1\r\nudpTelemetryEndpoints=127.0.0.1:30001\r\n");
        File.WriteAllText(Path.Combine(installation.RootDirectory, "Maps", "Tracks.ini"), "[General]\r\n");
        var game = new TestGame(installation.ExecutablePath);

        var result = new RBRGamePrerequisiteChecker().CheckPrerequisites(game);

        Assert.Equal(PrerequisitesCheckResultCode.OK, result.Code);
    }

    [Theory]
    [InlineData(false, null, "fileMissing", 0)]
    [InlineData(true, null, "fileMissing", 0)]
    [InlineData(true, "", "noSections", 0)]
    [InlineData(false, "[NGP]\r\nudpTelemetry=1\r\nudpTelemetry=0", "invalidLine", 3)]
    [InlineData(true, "[General]\r\n; a comment\r\n[unfinished", "invalidLine", 3)]
    public void FileCheckIdentifiesTheExactFileAndLineAtStartup(bool tracks, string? content, string reason, int line)
    {
        using var installation = new TemporaryRbrInstallation("RichardBurnsRally_SSE.exe");
        var game = new TestGame(installation.ExecutablePath);
        var main = Path.Combine(installation.RootDirectory, "RichardBurnsRally.ini");
        var path = tracks ? Path.Combine(installation.RootDirectory, "Maps", "Tracks.ini") : main;
        if (tracks) File.WriteAllText(main, "[NGP]\r\nudpTelemetry=1\r\n");
        if (content != null) File.WriteAllText(path, content);

        var failure = new RBRGamePrerequisiteChecker().CheckPrerequisites(game);
        Assert.False(failure.IsOK);
        Assert.Equal(PrerequisitesCheckResultCode.CONFIG_FILE_CORRUPTED, failure.Code);
        // The startup event forwards just these two fields.
        var prompt = GameSetupPrompt.Create(game, new() { Code = failure.Code, Params = failure.Params },
            key => key == "game.rbr.installation." + reason ? "File {0} line {1}" : key);
        Assert.Equal($"File {path} line {line}", prompt.Message);
        Assert.Null(prompt.ActionLabel);
        if (content != null) Assert.Equal(content, File.ReadAllText(path));
        else Assert.False(File.Exists(path));
    }

    [Fact]
    public void LockedFileIsReportedAsBusyAndCanBeRecheckedAfterRelease()
    {
        using var installation = new TemporaryRbrInstallation("RichardBurnsRally_SSE.exe");
        var game = new TestGame(installation.ExecutablePath);
        var main = Path.Combine(installation.RootDirectory, "RichardBurnsRally.ini");
        File.WriteAllText(main, "[NGP]\r\nudpTelemetry=1\r\nudpTelemetryEndpoints=127.0.0.1:30001\r\n");
        File.WriteAllText(Path.Combine(installation.RootDirectory, "Maps", "Tracks.ini"), "[General]\r\n");
        var checker = new RBRGamePrerequisiteChecker();
        using (File.Open(main, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = checker.CheckPrerequisites(game);
            Assert.Equal("game.rbr.installation.fileBusy", result.Params[2]);
            Assert.False(GameSetupPrompt.CanRepair(result));
        }
        Assert.Equal(PrerequisitesCheckResultCode.OK, checker.CheckPrerequisites(game).Code);
    }

    [Fact]
    public void StageLabelsRequireAnUnambiguousMapNumber()
    {
        foreach (string track in new[] { "", "UnknownTrack", "[]", "[1", "[-1]Stage", "[1x2]", "[99999999999]" })
            Assert.False(RBRGamePacenoteReader.TryParseStage(track, out _, out _));
        Assert.True(RBRGamePacenoteReader.TryParseStage("[467]Odry snow Night II", out var number, out var name));
        Assert.Equal(467, number);
        Assert.Equal("Odry snow Night II", name);
        Assert.True(RBRGamePacenoteReader.TryParseStage("[467]", out _, out _));
    }

    [Fact]
    public void EnabledTelemetryWithoutTheZtmzDestinationStillNeedsSetup()
    {
        using var installation = new TemporaryRbrInstallation("RichardBurnsRally_SSE.exe");
        var game = new TestGame(installation.ExecutablePath);
        var main = Path.Combine(installation.RootDirectory, "RichardBurnsRally.ini");
        File.WriteAllText(main, "[NGP]\r\nudpTelemetry=1\r\nudpTelemetryPort=6776\r\n");
        File.WriteAllText(Path.Combine(installation.RootDirectory, "Maps", "Tracks.ini"), "[General]\r\n");
        var checker = new RBRGamePrerequisiteChecker();
        Assert.Equal(PrerequisitesCheckResultCode.PORT_NOT_OPEN, checker.CheckPrerequisites(game).Code);
        checker.ForceFix(game);
        Assert.Contains("127.0.0.1:30001", File.ReadAllText(main));
        Assert.Equal(PrerequisitesCheckResultCode.OK, checker.CheckPrerequisites(game).Code);
    }

    [Theory]
    [InlineData("[Stage01]\r\nname=\"\"\r\n")]
    [InlineData("[Stage options]\r\nname=Ignore\r\n")]
    [InlineData("[Stage01\r\nname=Broken\r\n")]
    public void IncompletePersonalSettingsPreserveTheMainTrackList(string personal)
    {
        using var installation = new TemporaryRbrInstallation("RichardBurnsRally_SSE.exe");
        File.WriteAllText(Path.Combine(installation.RootDirectory, "Maps", "Tracks.ini"),
            "[Map01]\r\nStageName=First\r\nTrackName=Maps\\track-1\r\n[Map02]\r\nStageName=Second\r\nTrackName=Maps\\track-2\r\n");
        File.WriteAllText(Path.Combine(installation.RootDirectory, "rallysimfans_personal.ini"), personal);
        var reader = new RBRGamePacenoteReader();
        reader.Configure(new RBRGameInstallationConfig { ExecutablePath = installation.ExecutablePath });
        Assert.Equal("First", reader.GetTrackNameFromConfigById(1));
        Assert.Equal("Second", reader.GetTrackNameFromConfigById(2));
        Assert.Equal("Maps\\track-1", reader.TrackNoNameMap[1]);
    }

    [Fact]
    public void ExtraIniSectionsCannotClearValidStageNamesOrOverrides()
    {
        using var installation = new TemporaryRbrInstallation("RichardBurnsRally_SSE.exe");
        File.WriteAllText(Path.Combine(installation.RootDirectory, "Maps", "Tracks.ini"),
            "[Map01]\r\nStageName=First\r\nTrackName=Maps\\track-1\r\n[Extra]\r\nValue=1\r\n" +
            "[Map99999999999]\r\nStageName=Invalid\r\n[Map02]\r\nStageName=Second\r\nTrackName=Maps\\track-2\r\n");
        File.WriteAllText(Path.Combine(installation.RootDirectory, "rallysimfans_personal.ini"),
            "[Stage02]\r\nname=\"Custom name\"\r\n");
        var reader = new RBRGamePacenoteReader();
        reader.Configure(new RBRGameInstallationConfig { ExecutablePath = installation.ExecutablePath });
        Assert.Equal("First", reader.GetTrackNameFromConfigById(1));
        Assert.Equal("Custom name", reader.GetTrackNameFromConfigById(2));
        Assert.Equal(2, reader.TrackNoNameMap.Count);
    }

    [Fact]
    public void OnlyDuplicateDestinationsAreRepairedAndOtherDevicesKeepTheirTelemetry()
    {
        using var installation = new TemporaryRbrInstallation("RichardBurnsRally_SSE.exe");
        var game = new TestGame(installation.ExecutablePath);
        var main = Path.Combine(installation.RootDirectory, "RichardBurnsRally.ini");
        File.WriteAllText(Path.Combine(installation.RootDirectory, "Maps", "Tracks.ini"), "[General]\r\n");
        var checker = new RBRGamePrerequisiteChecker();
        const string header = "[NGP]\r\nudpTelemetry=1\r\nudpTelemetryEndpoints=192.168.0.5:30001";
        File.WriteAllText(main, header);
        Assert.Equal(PrerequisitesCheckResultCode.PORT_NOT_OPEN, checker.CheckPrerequisites(game).Code);
        File.WriteAllText(main, header + ",127.0.0.1:30001");
        Assert.Equal(PrerequisitesCheckResultCode.OK, checker.CheckPrerequisites(game).Code);
        File.WriteAllText(main, header + ",127.0.0.1:30001, 127.0.0.1:30001");
        var failure = checker.CheckPrerequisites(game);
        Assert.Equal(PrerequisitesCheckResultCode.CONFIG_FILE_ABNORMAL, failure.Code);
        var prompt = GameSetupPrompt.Create(game, failure,
            key => key == "dialog.gameSetup.abnormal" ? "Repeated {1}" : key);
        Assert.Equal("Repeated 127.0.0.1:30001", prompt.Message);
        Assert.NotNull(prompt.ActionLabel);
        checker.ForceFix(game);
        Assert.Equal(PrerequisitesCheckResultCode.OK, checker.CheckPrerequisites(game).Code);
        Assert.Contains("192.168.0.5:30001,127.0.0.1:30001", File.ReadAllText(main));
    }

    private sealed class TemporaryRbrInstallation : IDisposable
    {
        public TemporaryRbrInstallation(string executableName)
        {
            RootDirectory = Path.Combine(Path.GetTempPath(), $"ztmz-rbr-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path.Combine(RootDirectory, "Maps"));
            ExecutablePath = Path.Combine(RootDirectory, executableName);
            File.WriteAllText(ExecutablePath, string.Empty);
        }

        public string RootDirectory { get; }

        public string ExecutablePath { get; }

        public void Dispose()
        {
            if (Directory.Exists(RootDirectory))
            {
                Directory.Delete(RootDirectory, recursive: true);
            }
        }
    }

    private sealed class TestGame : IGame
    {
        public TestGame(string executablePath)
        {
            GameConfigurations = new Dictionary<string, IGameConfig>
            {
                [RBRGameInstallationConfig.Name] = new RBRGameInstallationConfig { ExecutablePath = executablePath },
                [UdpGameConfig.Name] = new UdpGameConfig { IPAddress = "127.0.0.1", Port = 30001 }
            };
        }

        public string WindowTitle => string.Empty;
        public string Name => global::ZTMZ.PacenoteTool.RBR.RBR.GameName;
        public string Description => string.Empty;
        public string ImageUri => string.Empty;
        public string Executable => "RichardBurnsRally_SSE";
        public IGamePacenoteReader GamePacenoteReader => null!;
        public IGameDataReader GameDataReader => null!;
        public IGamePrerequisiteChecker GamePrerequisiteChecker => null!;
        public Dictionary<string, IGameConfig> GameConfigurations { get; set; }
        public Dictionary<string, IGameConfig> DefaultGameConfigurations { get; } = new();
        public event Action<int, string>? onCustomMessage;
        public bool IsRunning { get; set; }
        public bool IsInitialized { get; set; }
        public int Order => 0;

        public void OnCustomMessage(int level, string message)
        {
            onCustomMessage?.Invoke(level, message);
        }
    }
}
