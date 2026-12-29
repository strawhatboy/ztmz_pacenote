using ZTMZ.PacenoteTool.RBR;
using System.Text.Json;

namespace ZTMZ.PacenoteTool.Tests.RBR;

public sealed class RBRPacenoteSelectionTest : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ztmz-selection-" + Guid.NewGuid().ToString("N"));
    private string Stage => Path.Combine(root, "Notes", "Stage");

    public RBRPacenoteSelectionTest()
    {
        Directory.CreateDirectory(Path.Combine(root, "Plugins"));
    }

    [Theory]
    [InlineData((int)RBRPacenoteSelectionStatus.NotConfigured)]
    [InlineData((int)RBRPacenoteSelectionStatus.Disabled)]
    [InlineData((int)RBRPacenoteSelectionStatus.StageMissing)]
    [InlineData((int)RBRPacenoteSelectionStatus.Unknown)]
    public void UnconfirmedSelectionsWarnWithoutClaimingTheMapDefaultIsActive(int status)
    {
        var selection = new RBRPacenoteSelection((RBRPacenoteSelectionStatus)status);
        Assert.Equal(2, selection.MessageLevel);
        Assert.False(selection.UseCustomDefinition);
        Assert.Contains("source_Unconfirmed", selection.SourceWarning(key => key));
        Assert.Contains("selection_Switch", selection.FormatMessage("Stage", key => key));
    }

    [Fact]
    public void MissingConfiguredDirectoryReportsTheExactFolderWithoutUsingItAsANoteFile()
    {
        Configure("Notes");
        var selection = Resolve();
        Assert.Equal(2, selection.MessageLevel);
        Assert.Equal(Path.Combine(root, "Notes"), selection.DirectoryPath);
        Assert.Empty(selection.FilePath);
        Assert.False(selection.UseCustomDefinition);
    }

    [Theory]
    [InlineData("Stage Janne Mod V3", true)]
    [InlineData("Stage 老王", true)]
    [InlineData("Stage LaoWang", true)]
    [InlineData("Stage Personal", false)]
    public void ExplicitCustomMarkersUseOnlyTheSelectedFilename(string name, bool recommended)
    {
        Configure(); Directory.CreateDirectory(Stage);
        File.WriteAllText(Path.Combine(Stage, "mypacenote_" + name + ".txt"), "");
        File.WriteAllText(Path.Combine(Stage, name + ".ini"), "");
        File.WriteAllText(Path.Combine(Stage, "Stage LuppisV3.ini"), "");
        var selection = Resolve();
        Assert.True(selection.UseCustomDefinition);
        Assert.Equal(recommended, selection.IsRecommended);
        Assert.Equal(recommended ? 1 : 2, selection.MessageLevel);
        Assert.Contains(name, selection.FormatMessage("Stage", key => key == selection.MessageKey ? "{1}" : key));
    }

    [Fact]
    public void EveryLanguageExplainsHowToSwitchWithoutExposingLocalPathsOnTheDashboard()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "lang"), "*.rbr.json");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            using var lang = JsonDocument.Parse(File.ReadAllText(file));
            var messages = lang.RootElement.GetProperty("game").GetProperty("rbr").GetProperty("message");
            string Text(string key) => key == "gameMods.title" ? "MOD_PAGE" :
                messages.GetProperty(key.Split('.').Last()).GetString()!;
            foreach (var status in Enum.GetValues<RBRPacenoteSelectionStatus>())
            {
                var selection = new RBRPacenoteSelection(status, @"D:\Private\Book.ini", DirectoryPath: @"D:\Private");
                var message = selection.FormatMessage("Stage #5", Text);
                var warning = selection.SourceWarning(Text);
                Assert.Contains("Stage #5", message);
                Assert.DoesNotContain("Private", warning);
                Assert.DoesNotContain("Book", warning);
                if (status == RBRPacenoteSelectionStatus.DirectoryMissing) Assert.Contains(@"D:\Private", message);
                if (selection.IsRecommended)
                {
                    Assert.Empty(warning);
                    Assert.DoesNotContain("MOD_PAGE", message);
                }
                else
                {
                    Assert.Contains("My Pacenotes", warning);
                    Assert.Contains("My Pacenotes", message);
                    Assert.Contains("Luppis V3", message);
                    Assert.Contains("MOD_PAGE", message);
                }
            }
        }
    }

    private void Configure(string path = "Notes") => File.WriteAllText(Path.Combine(root, "Plugins", "NGPCarMenu.ini"),
        "[Default]\nMyPacenotesPath=" + path);
    private RBRPacenoteSelection Resolve() => RBRPacenoteSelectionResolver.Resolve(root, "Stage");

    [Fact]
    public void DistinguishesMissingConfigDisabledPathAndMissingStage()
    {
        Assert.Equal(RBRPacenoteSelectionStatus.NotConfigured, Resolve().Status);
        Configure("\"DiSaBlEd\"");
        Assert.Equal(RBRPacenoteSelectionStatus.Disabled, Resolve().Status);
        Configure();
        Assert.Equal(RBRPacenoteSelectionStatus.DirectoryMissing, Resolve().Status);
        Directory.CreateDirectory(Path.Combine(root, "Notes"));
        Assert.Equal(RBRPacenoteSelectionStatus.StageMissing, Resolve().Status);
        Directory.CreateDirectory(Stage);
        Assert.Equal(RBRPacenoteSelectionStatus.Unknown, Resolve().Status);
    }

    [Fact]
    public void SelectedCustomFileWinsOverNewerDefaultAndUnrelatedReadme()
    {
        Configure(); Directory.CreateDirectory(Stage);
        File.WriteAllText(Path.Combine(Stage, "readme.txt"), "not a selection");
        File.WriteAllText(Path.Combine(Stage, "MYPACENOTE_Stage LuppisV3.TXT"), "");
        var selected = Path.Combine(Stage, "Stage LuppisV3.ini");
        File.WriteAllText(selected, "[P0]\ntype=21\nflag=0\ndistance=0");
        File.SetLastWriteTimeUtc(selected, DateTime.UtcNow.AddDays(-1));
        File.WriteAllText(Path.Combine(Stage, "Stage_default.ini"), "");
        var selection = Resolve();
        Assert.Equal(RBRPacenoteSelectionStatus.SelectedRecommended, selection.Status);
        Assert.Equal(selected, selection.FilePath);
        Assert.True(selection.UseCustomDefinition); // no high custom IDs required
        File.Delete(selected);
        Assert.Equal(RBRPacenoteSelectionStatus.Unknown, Resolve().Status);
        Assert.False(Resolve().UseCustomDefinition);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StandardFolderRequiresAMarkerAndHonoursExplicitSettings(bool commentedPath)
    {
        const string stage = "Odry snow Night II";
        var folder = Path.Combine(root, "Plugins", "NGPCarMenu", "MyPacenotes", stage);
        Directory.CreateDirectory(folder);
        if (commentedPath)
            File.WriteAllText(Path.Combine(root, "Plugins", "NGPCarMenu.ini"),
                "[Default]\r\n;MyPacenotesPath=Plugins\\NGPCarMenu\\MyPacenotes\r\n");
        var custom = Path.Combine(folder, stage + " LuppisV3.ini");
        var standard = Path.Combine(folder, stage + "_default.ini");
        File.WriteAllText(standard, "");
        File.WriteAllText(custom, "");
        File.SetLastWriteTimeUtc(standard, DateTime.UtcNow.AddDays(-1));
        RBRPacenoteSelection Read() => RBRPacenoteSelectionResolver.Resolve(root, stage);
        Assert.Equal(RBRPacenoteSelectionStatus.NotConfigured, Read().Status);
        File.WriteAllText(Path.Combine(folder, "mypacenote_latest.txt"), "");
        Assert.Equal(custom, Read().FilePath);
        Assert.True(Read().UseCustomDefinition);
        Configure("disabled");
        Assert.Equal(RBRPacenoteSelectionStatus.Disabled, Read().Status);
        Configure("Notes");
        Assert.Equal(RBRPacenoteSelectionStatus.DirectoryMissing, Read().Status);
    }

    [Fact]
    public void MissingSectionAndMissingKeyAreNotConfigurationErrors()
    {
        var config = Path.Combine(root, "Plugins", "NGPCarMenu.ini");
        File.WriteAllText(config, "[Other]\nValue=1");
        Assert.Equal(RBRPacenoteSelectionStatus.NotConfigured, Resolve().Status);
        File.WriteAllText(config, "[Default]\nOther=1");
        Assert.Equal(RBRPacenoteSelectionStatus.NotConfigured, Resolve().Status);
    }

    [Fact]
    public void PublicReaderUsesCustomSelectionEvenWithoutTracksIniOrHighIds()
    {
        Configure(); Directory.CreateDirectory(Stage);
        File.WriteAllText(Path.Combine(Stage, "mypacenote_Stage_LuppisV3.txt"), "");
        File.WriteAllText(Path.Combine(Stage, "Stage_LuppisV3.ini"), "[P0]\ntype=21\nflag=0\ndistance=0");
        var exe = Path.Combine(root, "RichardBurnsRally_SSE.exe");
        File.WriteAllText(exe, "");
        var reader = new RBRGamePacenoteReader();
        reader.Configure(new RBRGameInstallationConfig { ExecutablePath = exe });
        Assert.True(reader.IsUsingCustomPacenote("Stage"));
        Configure("disabled");
        Assert.False(reader.IsUsingCustomPacenote("Stage"));
    }

    [Fact]
    public void ExplicitDefaultFileUsesDefaultDefinitionAndWarnsEvenWithLuppisInstalled()
    {
        Configure(); Directory.CreateDirectory(Stage);
        var path = Path.Combine(Stage, "Stage_DEFAULT.ini");
        File.WriteAllText(path, "");
        File.WriteAllText(Path.Combine(Stage, "Stage LuppisV3.ini"), "");
        File.WriteAllText(Path.Combine(Stage, "mypacenote_Stage_DEFAULT.txt"), "");
        var selection = Resolve();
        Assert.Equal(path, selection.FilePath);
        Assert.Equal(RBRPacenoteSelectionStatus.DefaultSelected, selection.Status);
        Assert.False(selection.UseCustomDefinition);
        Assert.Equal(2, selection.MessageLevel);
        Assert.Contains("source_Default", selection.SourceWarning(key => key));
    }

    [Fact]
    public void DefaultAndConflictingMarkersDoNotClaimModIsMissing()
    {
        Configure(); Directory.CreateDirectory(Stage);
        File.WriteAllText(Path.Combine(Stage, "mypacenote_default.txt"), "");
        Assert.Equal(RBRPacenoteSelectionStatus.DefaultSelected, Resolve().Status);
        Assert.False(Resolve().UseCustomDefinition);
        File.WriteAllText(Path.Combine(Stage, "mypacenote_latest.txt"), "");
        Assert.Equal(RBRPacenoteSelectionStatus.Unknown, Resolve().Status);
    }

    [Fact]
    public void LatestSelectionHandlesMissingFilesDefaultCustomAndTies()
    {
        Configure(); Directory.CreateDirectory(Stage);
        File.WriteAllText(Path.Combine(Stage, "mypacenote_latest.txt"), "");
        Assert.Equal(RBRPacenoteSelectionStatus.Unknown, Resolve().Status);
        var standard = Path.Combine(Stage, "Stage_default.ini");
        var custom = Path.Combine(Stage, "Stage_LuppisV3.ini");
        File.WriteAllText(standard, ""); File.WriteAllText(custom, "");
        var time = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(standard, time);
        File.SetLastWriteTimeUtc(custom, time.AddMinutes(1));
        Assert.Equal(RBRPacenoteSelectionStatus.SelectedRecommended, Resolve().Status);
        File.SetLastWriteTimeUtc(standard, time.AddMinutes(2));
        Assert.Equal(RBRPacenoteSelectionStatus.DefaultSelected, Resolve().Status);
        File.SetLastWriteTimeUtc(custom, time.AddMinutes(2));
        var selection = Resolve();
        Assert.Equal(RBRPacenoteSelectionStatus.Unknown, selection.Status);
        Assert.Empty(selection.FilePath);
        Assert.Equal(2, selection.TiedFiles.Length);
    }

    [Fact]
    public void TiedTimestampsRequireOneCompleteLiveMatchBeforeChoosingADefinition()
    {
        var dir = Path.Combine(root, "Plugins", "NGPCarMenu", "MyPacenotes", "Stage");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "mypacenote_latest.txt"), "");
        var standard = Path.Combine(dir, "Stage_default.ini");
        var custom = Path.Combine(dir, "Stage LuppisV3.ini");
        const string common = "[PACENOTES]\ncount=2\n[P0]\ntype=21\nflag=0\ndistance=1e-05\n[P1]\ntype=22\ndistance=123,5\n";
        File.WriteAllText(standard, common + "flag=0\n");
        File.WriteAllText(custom, common + "flag=7\n");
        File.SetLastWriteTimeUtc(standard, DateTime.UnixEpoch.AddDays(1));
        File.SetLastWriteTimeUtc(custom, DateTime.UnixEpoch.AddDays(1));
        var disk = Resolve();
        Assert.Equal(2, disk.TiedFiles.Length);
        RBRPacenoteSelection Match(params RBRRawPacenote[] live) =>
            RBRPacenoteSelectionResolver.MatchTiedFiles(disk, live);
        var first = new RBRRawPacenote(21, 0, 1e-5f);
        var second = new RBRRawPacenote(22, 7, 123.5f);
        var selected = Match(second, first);
        Assert.Equal(custom, selected.FilePath);
        Assert.True(selected.UseCustomDefinition);
        Assert.Equal(1, selected.MessageLevel);
        Assert.Empty(selected.SourceWarning(key => key));
        var matchedDefault = Match(first, second with { Flag = 0 });
        Assert.Equal(standard, matchedDefault.FilePath);
        Assert.Equal(2, matchedDefault.MessageLevel);
        Assert.Contains("source_Default", matchedDefault.SourceWarning(key => key));
        Assert.Empty(Match().FilePath);
        Assert.Empty(Match(first, first).FilePath);
        Assert.Empty(Match(first, second with { Distance = 124 }).FilePath);
        Assert.Empty(Match(first, second with { Type = 23 }).FilePath);
        File.WriteAllText(standard, File.ReadAllText(custom));
        Assert.Empty(Match(first, second).FilePath);
    }

    [Fact]
    public void AbsolutePathAndBtbStageAreSupportedAndSelectionIsNotCached()
    {
        Configure('"' + Path.Combine(root, "Notes") + '"');
        Directory.CreateDirectory(Stage + " BTB");
        File.WriteAllText(Path.Combine(Stage + " BTB", "mypacenote_default.txt"), "");
        Assert.Equal(RBRPacenoteSelectionStatus.DefaultSelected, Resolve().Status);
        Configure("disabled");
        Assert.Equal(RBRPacenoteSelectionStatus.Disabled, Resolve().Status);
    }

    public void Dispose() => Directory.Delete(root, true);
}
