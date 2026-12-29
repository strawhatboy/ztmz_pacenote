using System.Text;
using Xunit;
using ZTMZ.PacenoteTool.RBR;

namespace ZTMZ.PacenoteTool.Tests.RBR;

public sealed class RBRLoadedPacenoteTest
{
    private const string Title = "Zloty Las - Witoszow LuppisV3_1";
    private const string PathName = @"L:\Richard Burns Rally\Plugins\NGPCarMenu\MyPacenotes\Zloty Las - Witoszow\" + Title + ".ini";

    private sealed class Image
    {
        public const uint Rsf = 0x50000000;
        public static readonly RBRNativeImage Plugin = new(Rsf,
            new(Rsf + 0x1000, 0x280000), new(Rsf + 0x290000, 0x70000), new(Rsf + 0x3c2000, 0x2000));
        public readonly Dictionary<uint, byte> Data = new();
        public Image()
        {
            Put(Plugin.Data.Start, new byte[Plugin.Data.Size]);
            Set(Rsf + 0x2a594c, Rsf + 0x12340);
            Set(0x7eac48, 0x200000); Set(0x200724, 0); Set(0x200728, 2);
            Set(0x1660804, 505); Set(Rsf + 0x3c20fc, 505);
            Set(0x7eaba8, 0x300000); Set(0x300010, 0x400000);
            Set(0x400020, 98); Set(0x400024, 0x600000);
            Put(Rsf + 0x3c261d, [1]);
            Put(Rsf + 0x3c27a0, Enumerable.Range(0, 92).Select(i => (byte)i).ToArray());
            String(Rsf + 0x3c2564, 0x700000, PathName);
            String(Rsf + 0x3c2574, 0x710000, Title);
        }
        public void String(uint address, uint buffer, string value)
        {
            var data = Encoding.UTF8.GetBytes(value);
            Set(address, Rsf + 0x2a594c); Set(address + 4, buffer);
            Set(address + 8, (uint)data.Length); Set(address + 12, (uint)data.Length);
            Put(buffer, data.Select((b, i) => (byte)(b ^ (i % 92))).ToArray());
        }
        public void Set(uint address, uint value) => Put(address, BitConverter.GetBytes(value));
        public void Put(uint address, byte[] bytes) { for (uint i = 0; i < bytes.Length; i++) Data[address + i] = bytes[i]; }
        public byte[]? Read(uint address, int count)
        {
            var result = new byte[count];
            for (uint i = 0; i < count; i++) if (!Data.TryGetValue(address + i, out result[i])) return null;
            return result;
        }
        public RBRLoadedPacenote? Capture(int map = 505) => new RBRLoadedPacenoteReader(0x400000, Plugin, Read).Read(map);
    }

    [Fact]
    public void ReadsCurrentTitleAndLongPathUsingRepeatingKey()
    {
        var loaded = new Image().Capture();
        Assert.NotNull(loaded);
        Assert.Equal(Title, loaded.Title);
        Assert.Equal(PathName, loaded.FilePath);
    }

    [Fact]
    public void UnsupportedProcessIsNotRead()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        Assert.Null(RBRLoadedPacenoteReader.Create(process, IntPtr.Zero));
    }

    [Fact]
    public void RebuiltPluginCanMoveTheSelectionAndStringType()
    {
        var image = new Image();
        var previous = Image.Plugin.Data.Start;
        var updated = previous + 0x1000;
        image.Put(updated, image.Read(previous, 0x1000)!);
        image.Put(previous, new byte[0x1000]);
        const uint newType = Image.Rsf + 0x2a6f80;
        image.Set(newType, Image.Rsf + 0x12380);
        image.Set(updated + 0x564, newType);
        image.Set(updated + 0x574, newType);
        Assert.Equal(Title, image.Capture()?.Title);
    }

    [Fact]
    public void TwoPlausibleSelectionsFallBackToDisk()
    {
        var image = new Image();
        var start = Image.Plugin.Data.Start;
        image.Put(start + 0x1000, image.Read(start, 0x1000)!);
        Assert.Null(image.Capture());
    }

    [Fact]
    public void UnreadableOrOversizedPluginDataCannotTriggerAnUnboundedRead()
    {
        var image = new Image();
        image.Data.Remove(Image.Plugin.Data.Start);
        Assert.Null(image.Capture());
        var invalid = Image.Plugin with { Data = new(Image.Plugin.Data.Start, int.MaxValue) };
        byte[]? Read(uint address, int size)
        {
            Assert.NotEqual(invalid.Data.Start, address);
            return image.Read(address, size);
        }
        Assert.Null(new RBRLoadedPacenoteReader(0x400000, invalid, Read).Read(505));
    }

    [Fact]
    public void UnicodeTitleAndPathArePreserved()
    {
        var image = new Image();
        const string title = "测试赛道 LuppisV3";
        const string path = @"L:\路书\" + title + ".ini";
        image.String(Image.Rsf + 0x3c2564, 0x700000, path);
        image.String(Image.Rsf + 0x3c2574, 0x710000, title);
        var loaded = image.Capture();
        Assert.NotNull(loaded);
        Assert.Equal(title, loaded.Title);
        Assert.Equal(path, loaded.FilePath);
    }

    [Theory]
    [InlineData(3)] [InlineData(5)] [InlineData(6)] [InlineData(9)] [InlineData(10)] [InlineData(12)]
    public void StaleTitleInMenusAndLoadingIsRejected(uint state)
    {
        var image = new Image(); image.Set(0x200728, state);
        Assert.Null(image.Capture());
    }

    [Theory]
    [InlineData(0x200724, 3)] // restart transition
    [InlineData(0x1660804, 151)] // new native stage
    [InlineData(Image.Rsf + 0x3c20fc, 151)] // RSF still on another stage
    [InlineData(0x400020, 0)] // no loaded pacenotes
    [InlineData(Image.Rsf + 0x3c2580, 0)] // title reset for new load
    [InlineData(Image.Rsf + 0x3c2580, 100000)] // corrupt length
    [InlineData(Image.Rsf + 0x3c2574, 0)] // wrong string layout
    [InlineData(Image.Rsf + 0x2a594c, Image.Rsf + 0x3c2100)] // type points into writable data
    [InlineData(Image.Rsf + 0x3c261d, 0)] // not initialized
    [InlineData(0x400020, 100001)] // invalid array size
    [InlineData(0x400024, 0)] // missing array
    public void IncompleteOrMismatchedContextIsRejected(uint address, uint value)
    {
        var image = new Image(); image.Set(address, value);
        Assert.Null(image.Capture());
    }

    [Fact]
    public void MissingMemoryDoesNotProduceDefaultSelection()
    {
        var image = new Image(); image.Data.Remove(0x710000);
        Assert.Null(image.Capture());
    }

    [Fact]
    public void DiskFallbackCanMatchACompleteNativeArrayWithoutThePlugin()
    {
        var image = new Image();
        image.Set(0x400020, 2);
        image.Set(0x600000, 21);
        image.Set(0x600004, 0);
        image.Put(0x600008, BitConverter.GetBytes(-2f));
        image.Set(0x60000c, 22);
        image.Set(0x600010, 7);
        image.Put(0x600014, BitConverter.GetBytes(123.5f));
        Assert.Equal(new RBRRawPacenote[] { new(21, 0, -2), new(22, 7, 123.5f) },
            RBRPacenoteTable.ReadRecords(0x400000, image.Read));
        image.Put(0x600014, BitConverter.GetBytes(float.NaN));
        Assert.Null(RBRPacenoteTable.ReadRecords(0x400000, image.Read));
    }

    [Fact]
    public void DiskFallbackRejectsPartialOrReplacedArrays()
    {
        var image = new Image();
        image.Set(0x400020, 1);
        byte[]? Read(uint at, int size)
        {
            if (at != 0x600000) return image.Read(at, size);
            image.Set(0x400024, 0x610000);
            return new byte[size];
        }
        Assert.Null(RBRPacenoteTable.ReadRecords(0x400000, Read));
        Assert.Null(RBRPacenoteTable.ReadRecords(0x400000, (at, size) =>
            at == 0x610000 ? new byte[size - 1] : image.Read(at, size)));
        image.Set(0x400024, uint.MaxValue - 4);
        Assert.Null(RBRPacenoteTable.ReadHeader(0x400000, image.Read));
    }

    [Fact]
    public void InPlaceTitleReplacementDuringReadIsRejected()
    {
        var image = new Image(); int titleReads = 0;
        byte[]? Read(uint address, int count)
        {
            if (address == 0x710000 && ++titleReads == 2) image.Data[address] ^= 1;
            return image.Read(address, count);
        }
        Assert.Null(new RBRLoadedPacenoteReader(0x400000, Image.Plugin, Read).Read(505));
    }

    [Fact]
    public void TitleMustMatchActualLoadedFile()
    {
        var image = new Image(); image.String(Image.Rsf + 0x3c2574, 0x710000, "Previous LuppisV3");
        Assert.Null(image.Capture());
    }

    [Theory]
    [InlineData((int)RBRPacenoteSelectionStatus.Unknown)]
    [InlineData((int)RBRPacenoteSelectionStatus.DefaultSelected)]
    [InlineData((int)RBRPacenoteSelectionStatus.NotConfigured)]
    [InlineData((int)RBRPacenoteSelectionStatus.Disabled)]
    public void LoadedLuppisOverridesDiskMarkersAndReplacesStaleWarningWithSuccess(int status)
    {
        var disk = new RBRPacenoteSelection((RBRPacenoteSelectionStatus)status, @"L:\Notes\Stage_default.ini");
        var selected = RBRPacenoteSelectionResolver.PreferLoaded(disk, new Image().Capture(), 505);
        Assert.Equal(RBRPacenoteSelectionStatus.LoadedRecommended, selected.Status);
        Assert.Equal(PathName, selected.FilePath);
        Assert.True(selected.UseCustomDefinition);
        Assert.Empty(selected.SourceWarning(key => key));
        Assert.Equal(1, selected.MessageLevel);
        Assert.Equal(Title, selected.LoadedTitle);
    }

    [Theory]
    [InlineData("Stage luPPisV3_1.1", (int)RBRPacenoteSelectionStatus.LoadedRecommended, true, 1)]
    [InlineData("Stage JanneMod V3", (int)RBRPacenoteSelectionStatus.LoadedRecommended, true, 1)]
    [InlineData("Stage JANNE-v3", (int)RBRPacenoteSelectionStatus.LoadedRecommended, true, 1)]
    [InlineData("Stage 老王版", (int)RBRPacenoteSelectionStatus.LoadedRecommended, true, 1)]
    [InlineData("Stage Lao Wang", (int)RBRPacenoteSelectionStatus.LoadedRecommended, true, 1)]
    [InlineData("Stage_DEFAULT", (int)RBRPacenoteSelectionStatus.LoadedDefault, false, 2)]
    [InlineData("Luppis_default", (int)RBRPacenoteSelectionStatus.LoadedDefault, false, 2)]
    [InlineData("Stage MyNotes", (int)RBRPacenoteSelectionStatus.LoadedOther, true, 2)]
    public void LiveTitleDeterminesWarningIndependentlyOfCustomMapping(string title, int status, bool custom, int level)
    {
        var selected = RBRPacenoteSelectionResolver.PreferLoaded(new(RBRPacenoteSelectionStatus.SelectedRecommended),
            new(505, title, @"L:\Notes\Luppis\" + title + ".ini"), 505);
        Assert.Equal((RBRPacenoteSelectionStatus)status, selected.Status);
        Assert.Equal(custom, selected.UseCustomDefinition);
        Assert.Equal(level, selected.MessageLevel);
        Assert.Equal(level == 1, selected.SourceWarning(key => key).Length == 0);
        Assert.Equal(level == 2, selected.FormatMessage("Stage", key => key).Contains("selection_Switch"));
    }

    [Fact]
    public void UnknownRuntimeOrAnotherStageKeepsDiskEvidence()
    {
        var disk = new RBRPacenoteSelection(RBRPacenoteSelectionStatus.Unknown);
        Assert.Same(disk, RBRPacenoteSelectionResolver.PreferLoaded(disk, null, 505));
        Assert.Same(disk, RBRPacenoteSelectionResolver.PreferLoaded(disk, new Image().Capture(), 151));
    }
}
