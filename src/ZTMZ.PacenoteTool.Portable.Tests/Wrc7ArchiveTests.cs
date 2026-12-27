using System.Text;
using Xunit;
using ZTMZ.PacenoteTool.KT;

public sealed class Wrc7ArchiveTests
{
    private const string Notes = """
        PaceNotes = {
          LEFT_4 = { DetailedSound = "PN_Left4", AccessibleSound = "PN_Left4" },
        }
        """;
    private const string Blocks = """
        PaceNoteBlocks = {
          Block_001 = { "LEFT_4" },
        }
        """;

    [Fact]
    public void InstalledVoiceTablesCanBeReadWithoutTelemetryResources()
    {
        InDirectory(root =>
        {
            Write(root, "NOTES.PKG", "COMMON\\PACENOTES.CFG", Notes);
            var seven = KtGameResources.LoadWrc7(root);
            Assert.Null(seven.Names);
            Assert.Empty(seven.Stages);
            Assert.Contains("RALLIES.CFG", seven.TelemetryError);
            Assert.Equal("LEFT_4", Assert.Single(seven.Pacenotes!.Candidates("PN_Left4", false)));

            Write(root, "BLOCKS.PKG", "COMMON\\PACENOTEBLOCKS.CFG", Blocks);
            var nine = KtGameResources.LoadWrc9(root);
            Assert.Null(nine.Names);
            Assert.Contains("CARS.CFG", nine.TelemetryError);
            Assert.True(nine.Pacenotes!.TryResolve("Block_001", out var atoms));
            Assert.Equal("LEFT_4", Assert.Single(atoms));
        });
    }

    [Fact]
    public void InvalidOrMissingVoiceTablesCannotStartACatalog()
    {
        InDirectory(root =>
        {
            Write(root, "NOTES.PKG", "PACENOTES.CFG", Notes);
            Assert.Null(KtGameResources.LoadWrc9(root).Pacenotes);
            Write(root, "BLOCKS.PKG", "PACENOTEBLOCKS.CFG", Blocks.Replace("LEFT_4", "UNKNOWN"));
            Assert.Null(KtGameResources.LoadWrc9(root).Pacenotes);
            Write(root, "NOTES.PKG", "PACENOTES.CFG", "bad data");
            Assert.Null(KtGameResources.LoadWrc7(root).Pacenotes);
        });
    }

    private static void WriteTelemetry(string root)
    {
        Write(root, "STAGES.PKG", "RALLIES.CFG", "Name = LocalesId.STAGENAME_MC_SS2, SelectiveLoadId = 3");
        Write(root, "IDS.PKG", "LOCALISATION.LUA", "STAGENAME_MC_SS2 = 0,\nCAR = 1,");
        Write(root, "CARS.PKG", "CARS.CFG", "TestCar = {\nName = LocalesId.CAR,\nCategory = WrcChampionships.WRC,\n}");
        Write(root, "NAMES.PKG", "LOCALISATION_EN.PLOC", new byte[4].Concat(Encoding.Unicode.GetBytes("Stage\0Car\0")).ToArray());
    }

    [Fact]
    public void TelemetrySurvivesUnavailableOrMalformedVoiceDefinitions()
    {
        InDirectory(root =>
        {
            WriteTelemetry(root);
            var seven = KtGameResources.LoadWrc7(root);
            Assert.Null(seven.Pacenotes);
            Assert.Equal("Stage", seven.Names!.Name("STAGENAME_MC_SS2"));
            var nine = KtGameResources.LoadWrc9(root);
            Assert.Null(nine.Pacenotes);
            Assert.Equal("WRC", nine.Names!.Class(1));

            Write(root, "NOTES.PKG", "PACENOTES.CFG", "bad data");
            Write(root, "BLOCKS.PKG", "PACENOTEBLOCKS.CFG", Blocks);
            nine = KtGameResources.LoadWrc9(root);
            Assert.Null(nine.Pacenotes);
            Assert.NotNull(nine.Names);

            Write(root, "NOTES.PKG", "PACENOTES.CFG", Notes);
            Assert.Null(KtGameResources.LoadWrc9(root, liveAudio: false).Pacenotes);
            Assert.Null(KtGameResources.LoadWrc9(root, telemetry: false).Names);
        });
    }

    [Fact]
    public void OptionalTelemetryErrorsDoNotDiscardValidVoiceTables()
    {
        InDirectory(root =>
        {
            Write(root, "NOTES.PKG", "PACENOTES.CFG", Notes);
            Write(root, "BLOCKS.PKG", "PACENOTEBLOCKS.CFG", Blocks);
            WriteTelemetry(root);
            var seven = KtGameResources.LoadWrc7(root);
            Assert.Null(seven.TelemetryError);
            Assert.Equal(("STAGENAME_MC_SS2", 8), Assert.Single(seven.Stages));
            Assert.Equal("Stage", seven.Names!.Name("STAGENAME_MC_SS2"));
            var nine = KtGameResources.LoadWrc9(root);
            Assert.Null(nine.TelemetryError);
            Assert.Equal("WRC", nine.Names!.Class(1));

            Write(root, "NAMES.PKG", "LOCALISATION_EN.PLOC", "broken");
            var degraded = KtGameResources.LoadWrc9(root);
            Assert.Null(degraded.Names);
            Assert.NotNull(degraded.TelemetryError);
            Assert.Equal(1, degraded.Pacenotes!.BlockCount);

            var path = Write(root, "STAGES.PKG", "RALLIES.CFG", "bad payload");
            using (var stream = File.OpenWrite(path)) stream.SetLength(stream.Length - 1);
            var damaged = KtGameResources.LoadWrc7(root);
            Assert.Null(damaged.Names);
            Assert.NotNull(damaged.TelemetryError);
            Assert.Equal(1, damaged.Pacenotes!.AtomCount);
        });
    }

    [Fact]
    public void ReadsPlainV2AndUsesNewestPatch()
    {
        InDirectory(root =>
        {
            Write(root, "CHUNK_0_PART0000.PKG", "COMMON\\CARS.CFG", "base");
            Write(root, "CHUNK_0_PATCH0001.PKG", "COMMON\\CARS.CFG", "patch1");
            Write(root, "CHUNK_0_PATCH0003.PKG", "COMMON\\CARS.CFG", "patch3");
            var data = WrcGenerationsArchive.ReadResources(root,
                new HashSet<string> { "CARS.CFG" }, legacyWrc7: true);
            Assert.Equal("patch3", Encoding.UTF8.GetString(data["CARS.CFG"]));
        });
    }

    [Fact]
    public void FullResourcePathsDistinguishStagesWithIdenticalFilenames()
    {
        InDirectory(root =>
        {
            Write(root, "CHUNK_0_PART0000.PKG", "PACENOTES\\MC\\SS2.CFG", "monaco");
            Write(root, "CHUNK_1_PART0000.PKG", "PACENOTES\\FI\\SS2.CFG", "finland");
            var data = WrcGenerationsArchive.ReadResources(root,
                new HashSet<string> { "PACENOTES\\MC\\SS2.CFG", "PACENOTES\\FI\\SS2.CFG" }, legacyWrc7: true);
            Assert.Equal("monaco", Encoding.UTF8.GetString(data["PACENOTES\\MC\\SS2.CFG"]));
            Assert.Equal("finland", Encoding.UTF8.GetString(data["PACENOTES\\FI\\SS2.CFG"]));
        });
    }

    [Fact]
    public void RejectsTruncatedPayload()
    {
        InDirectory(root =>
        {
            var path = Write(root, "CHUNK_0_PART0000.PKG", "CARS.CFG", "base");
            using (var stream = File.OpenWrite(path)) stream.SetLength(stream.Length - 1);
            Assert.Throws<InvalidDataException>(() => WrcGenerationsArchive.ReadResources(root,
                new HashSet<string> { "CARS.CFG" }, legacyWrc7: true));
        });
    }

    private static void InDirectory(Action<string> action)
    {
        var root = Path.Combine(Path.GetTempPath(), "ztmz-wrc7-archive-" + Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(root, "WIN32", "PKG"));
        try { action(root); }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string Write(string root, string file, string name, string text) =>
        Write(root, file, name, Encoding.UTF8.GetBytes(text));

    private static string Write(string root, string file, string name, byte[] bytes)
    {
        var path = Path.Combine(root, "WIN32", "PKG", file);
        var key = Encoding.UTF8.GetBytes(name);
        var indexSize = 4 + key.Length + 80;
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(Encoding.ASCII.GetBytes("PPKG"));
        writer.Write(2u);
        writer.Write(0u);
        writer.Write((uint)indexSize);
        writer.Write(new byte[32]);
        writer.Write((uint)key.Length);
        writer.Write(key);
        writer.Write(0u);
        writer.Write((ulong)(48 + indexSize));
        writer.Write(0UL);
        writer.Write((ulong)bytes.Length);
        writer.Write((ulong)bytes.Length);
        writer.Write(0u);
        writer.Write(new byte[40]);
        writer.Write(Encoding.ASCII.GetBytes("PKGB"));
        writer.Write(bytes);
        writer.Write(Encoding.ASCII.GetBytes("PKGE"));
        return path;
    }
}
