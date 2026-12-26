using Dapper;
using Microsoft.Data.Sqlite;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.RBR;
using RallyGame = ZTMZ.PacenoteTool.RBR.RBR;

namespace ZTMZ.PacenoteTool.Tests.RBR;

public class RBRPacenoteMappingTest
{
    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public void IniDistancesAreIndependentOfWindowsRegion(string region)
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new(region);
            Assert.True(RBRGamePacenoteReader.TryReadIniDistance("125.500", out var dot));
            Assert.True(RBRGamePacenoteReader.TryReadIniDistance("125,500", out var comma));
            Assert.Equal(125.5f, dot);
            Assert.Equal(dot, comma);
            Assert.False(RBRGamePacenoteReader.TryReadIniDistance("NaN", out _));
            Assert.False(RBRGamePacenoteReader.TryReadIniDistance("1,234.5", out _));
            Assert.False(RBRGamePacenoteReader.TryReadIniDistance(null, out _));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public void MissingConfiguredDefinitionDoesNotAbortGameInitializationAndCanRecover()
    {
        var game = new ZTMZ.PacenoteTool.RBR.RBR();
        var configurations = game.DefaultGameConfigurations;
        var common = (ZTMZ.PacenoteTool.Base.Game.CommonGameConfigs)
            configurations[ZTMZ.PacenoteTool.Base.Game.CommonGameConfigs.Name];
        var settingIndex = common.PropertyName.Keys.ToList().IndexOf(
            "game.rbr.additional_settings.additional_pacenote_def");
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.zdb");
        common.PropertyValue[settingIndex] = missing;

        game.GameConfigurations = configurations;

        Assert.Equal(missing, common.PropertyValue[settingIndex]);
        Assert.Null(RBRScriptResource.Instance.DBPath);
        var warnings = new List<int>();
        game.onCustomMessage += (level, _) => warnings.Add(level);
        Assert.False(RBRGamePacenoteReader.EnsurePacenoteDefinition(game, missing));
        Assert.Equal(new[] { 2 }, warnings);
        Assert.False(File.Exists(missing));

        common.PropertyValue[settingIndex] = GetRbrDatabasePath("jannemod_v3.zdb");
        game.GameConfigurations = configurations;
        Assert.True(RBRGamePacenoteReader.EnsurePacenoteDefinition(game,
            GetRbrDatabasePath("jannemod_v3.zdb")));
        Assert.NotEmpty(RBRScriptResource.Instance.PacenoteId2ZTMZIds);
        Assert.Single(warnings);
    }

    [Fact]
    public void RelocatedBundledDefinitionIsValidatedSavedOnceAndReusedAfterRestart()
    {
        var root = Directory.CreateTempSubdirectory("ztmz-rbr-relocated-");
        try
        {
            var games = root.CreateSubdirectory(Path.Combine("RBR", "路书配置", "games")).FullName;
            var current = Path.Combine(games, "jannemod_v3.zdb");
            var old = Path.Combine(root.FullName, "RBRL", "路书配置", "games", "jannemod_v3.zdb");
            File.Copy(GetRbrDatabasePath("jannemod_v3.zdb"), current);
            var configFile = Path.Combine(games, RallyGame.GameName + ".json");
            var game = new RallyGame(current);
            var settings = (CommonGameConfigs)game.GameConfigurations[CommonGameConfigs.Name];
            settings[RallyGame.PacenoteDefinitionConfigKey] = old;
            settings[RallyGame.UseInstalledCodriverAudioConfigKey] = true;
            Config.SaveGameConfigToPath(game, configFile);

            // Reproduce the startup order: load the built-in mapping, then read saved settings.
            game = new RallyGame(current);
            game.GameConfigurations = Config.LoadGameConfigFromPath(game, configFile);
            Assert.Equal(current, RBRScriptResource.Instance.DBPath);
            Assert.NotEmpty(RBRScriptResource.Instance.PacenoteId2ZTMZIds);
            Assert.True(game.MigrateGameConfiguration());
            Config.SaveGameConfigToPath(game, configFile);
            Assert.False(game.MigrateGameConfiguration());
            Assert.False(File.Exists(old));

            var restarted = new RallyGame(current);
            var persisted = Config.LoadGameConfigFromPath(restarted, configFile);
            var common = (CommonGameConfigs)persisted[CommonGameConfigs.Name];
            Assert.Equal(current, common[RallyGame.PacenoteDefinitionConfigKey]);
            Assert.Equal(true, common[RallyGame.UseInstalledCodriverAudioConfigKey]);
            restarted.GameConfigurations = persisted;
            Assert.False(restarted.MigrateGameConfiguration());
            Assert.True(RBRGamePacenoteReader.EnsurePacenoteDefinition(restarted, GetRbrDatabasePath("default.zdb")));
            Assert.True(RBRGamePacenoteReader.EnsurePacenoteDefinition(restarted,
                (string)common[RallyGame.PacenoteDefinitionConfigKey]));
            Assert.Equal(current, RBRScriptResource.Instance.DBPath);
        }
        finally { root.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("missing replacement")]
    [InlineData("invalid replacement")]
    [InlineData("different filename")]
    [InlineData("different directory")]
    [InlineData("relative path")]
    [InlineData("existing override")]
    [InlineData("damaged override")]
    public void DoesNotReplaceUserChoicesOrPersistUnusableMappings(string scenario)
    {
        var root = Directory.CreateTempSubdirectory("ztmz-rbr-override-");
        try
        {
            var bundled = Path.Combine(root.CreateSubdirectory("games").FullName, "jannemod_v3.zdb");
            var old = root.CreateSubdirectory(Path.Combine("other", "games")).FullName;
            var configured = scenario switch
            {
                "different filename" => Path.Combine(old, "my-mapping.zdb"),
                "different directory" => Path.Combine(root.FullName, "other", "jannemod_v3.zdb"),
                "relative path" => Path.Combine(root.Name, "games", "jannemod_v3.zdb"),
                _ => Path.Combine(old, "jannemod_v3.zdb")
            };
            if (scenario == "invalid replacement") File.WriteAllText(bundled, "invalid");
            else if (scenario != "missing replacement") File.Copy(GetRbrDatabasePath("jannemod_v3.zdb"), bundled);
            if (scenario == "existing override") File.Copy(GetRbrDatabasePath("default.zdb"), configured);
            if (scenario == "damaged override") File.WriteAllText(configured, "invalid");

            var game = new RallyGame(bundled);
            var configurations = game.DefaultGameConfigurations;
            var settings = (CommonGameConfigs)configurations[CommonGameConfigs.Name];
            settings[RallyGame.PacenoteDefinitionConfigKey] = configured;
            game.GameConfigurations = configurations;
            Assert.False(game.MigrateGameConfiguration());
            Assert.Equal(configured, settings[RallyGame.PacenoteDefinitionConfigKey]);
            Assert.Equal(scenario == "existing override" ? configured : null, RBRScriptResource.Instance.DBPath);
            if (scenario != "existing override") Assert.Empty(RBRScriptResource.Instance.PacenoteId2ZTMZIds);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void JannemodEncodingCarriesCustomTypeAndModifiersInTheFlag()
    {
        var encoding = RBRGamePacenoteReader.DecodePacenoteEncoding(
            standardPacenoteType: 12,
            encodedFlags: 205537536);

        Assert.Equal(new RBRPacenoteEncoding(12, 392, 0x4100), encoding);
    }

    [Fact]
    public void RuntimeConsumedBitDoesNotChangeTheEncodedCustomType()
    {
        var encoding = RBRGamePacenoteReader.DecodePacenoteEncoding(
            standardPacenoteType: 12,
            encodedFlags: unchecked((int)0x8C404100));

        Assert.Equal(new RBRPacenoteEncoding(12, 392, 0x4100), encoding);
    }

    [Fact]
    public void StandardPacenoteWithoutCustomEncodingKeepsItsType()
    {
        var encoding = RBRGamePacenoteReader.DecodePacenoteEncoding(
            standardPacenoteType: 12,
            encodedFlags: 0x4100);

        Assert.Equal(new RBRPacenoteEncoding(12, 0, 0x4100), encoding);
    }

    [Fact]
    public async Task LeftEntryChicaneMapsToItsDedicatedZtmzTokenWithoutFallback()
    {
        var repositoryRoot = FindRepositoryRoot();
        var rbrDatabasePath = Path.Combine(
            repositoryRoot,
            "src",
            "ZTMZ.PacenoteTool.RBR",
            "jannemod_v3.zdb");
        var ztmzDatabasePath = Path.Combine(
            repositoryRoot,
            "src",
            "ZTMZ.PacenoteTool.Base",
            "data.zdb");

        await RBRScriptResource.Instance.LoadData(rbrDatabasePath);

        Assert.All(RBRScriptResource.Instance.Pacenotes, pacenote =>
        {
            Assert.NotNull(pacenote.name);
            Assert.NotNull(pacenote.description);
            Assert.NotNull(pacenote.category);
        });

        var ztmzIds = Assert.Contains(392, RBRScriptResource.Instance.PacenoteId2ZTMZIds);
        var ztmzId = Assert.Single(ztmzIds);
        Assert.Equal(126, ztmzId);

        using var connection = OpenReadOnly(ztmzDatabasePath);
        var tokens = connection.Query<(string filename, bool is_primary)>(
                "SELECT filename, is_primary FROM pacenote_filenames WHERE id = @ztmzId",
                new { ztmzId })
            .ToList();

        Assert.Contains(tokens, token => token.filename == "left_entry_chicane");
        Assert.Contains(tokens, token => token.filename == "detail_left_entry_chicane");
        Assert.Equal("left_entry_chicane", Assert.Single(tokens, token => token.is_primary).filename);
        Assert.DoesNotContain(tokens, token => token.filename is "twisty" or "detail_twisty" or "kinks" or "detail_kinks");
        Assert.Equal(0, connection.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM pacenote_fallbacks WHERE id = @ztmzId",
            new { ztmzId }));
    }

    [Theory]
    [InlineData("default.zdb")]
    [InlineData("jannemod_v3.zdb")]
    public void RbrDatabasesDoNotContainAccidentalDuplicateMappings(string databaseName)
    {
        using var connection = OpenReadOnly(GetRbrDatabasePath(databaseName));

        Assert.Equal(0, connection.ExecuteScalar<int>(
            """
            SELECT COUNT(*)
            FROM (
                SELECT id, ztmz_id, order_id
                FROM pacenote_ztmz
                GROUP BY id, ztmz_id, order_id
                HAVING COUNT(*) > 1
            )
            """));
        foreach (var sourceId in new[] { 243, 302 })
        {
            Assert.Equal(1, connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM pacenote_ztmz WHERE id = @sourceId",
                new { sourceId }));
        }
    }

    [Theory]
    [InlineData("default.zdb")]
    [InlineData("jannemod_v3.zdb")]
    public void ExplicitLinksAndShortDistanceHavePlayableMappings(string database)
    {
        using var mapping = OpenReadOnly(GetRbrDatabasePath(database));
        using var vocabulary = OpenReadOnly(Path.Combine(FindRepositoryRoot(), "src", "ZTMZ.PacenoteTool.Base", "data.zdb"));
        foreach (var (id, expected) in new[] { (4083, "into"), (4084, "and"), (149, "20") })
        {
            var target = mapping.QuerySingle<int>("SELECT ztmz_id FROM pacenote_ztmz WHERE id = @id", new { id });
            Assert.Equal(expected, vocabulary.QuerySingle<string>(
                "SELECT filename FROM pacenote_filenames WHERE id = @target AND is_primary = 1", new { target }));
        }
    }

    [Fact]
    public void DefaultRbrDatabaseMapsKnownIncorrectCallsCorrectly()
    {
        using var connection = OpenReadOnly(GetRbrDatabasePath("default.zdb"));

        Assert.Equal(
            new[] { 180 },
            connection.Query<int>(
                "SELECT ztmz_id FROM pacenote_ztmz WHERE id = 2156 ORDER BY order_id").ToArray());
        Assert.Equal(
            new[] { 62, 166 },
            connection.Query<int>(
                "SELECT ztmz_id FROM pacenote_ztmz WHERE id = 2190 ORDER BY order_id").ToArray());
    }

    [Fact]
    public void WallPositionFallbacksUseWallRatherThanTree()
    {
        var repositoryRoot = FindRepositoryRoot();
        using var connection = OpenReadOnly(Path.Combine(
            repositoryRoot,
            "src",
            "ZTMZ.PacenoteTool.Base",
            "data.zdb"));

        Assert.Equal(
            new[] { 113, 252 },
            connection.Query<int>(
                "SELECT fallback_id FROM pacenote_fallbacks WHERE id = 253 ORDER BY order_id").ToArray());
        Assert.Equal(
            new[] { 153, 252 },
            connection.Query<int>(
                "SELECT fallback_id FROM pacenote_fallbacks WHERE id = 254 ORDER BY order_id").ToArray());
    }

    private static SqliteConnection OpenReadOnly(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }

    private static string GetRbrDatabasePath(string databaseName)
    {
        return Path.Combine(
            FindRepositoryRoot(),
            "src",
            "ZTMZ.PacenoteTool.RBR",
            databaseName);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, ".git")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new DirectoryNotFoundException("Could not locate the repository root.");
    }
}
