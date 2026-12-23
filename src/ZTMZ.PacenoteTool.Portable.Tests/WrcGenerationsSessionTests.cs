using System.Buffers.Binary;
using System.Text;
using Xunit;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.KT;

public sealed class WrcGenerationsSessionTests
{
    [Theory]
    [InlineData(1, 1000, true)]
    [InlineData(61125, 1000, true)] // Rally Sanremo - Ronde
    [InlineData(65536, 1000, true)]
    [InlineData(127999, 1000, true)]
    [InlineData(128000, 1000, false)] // addressable padding outside the logical table
    [InlineData(128000, 2000, true)]  // same slot after growth
    [InlineData(255999, 2000, true)]
    [InlineData(256000, 2000, false)]
    [InlineData(1, 0, false)]
    [InlineData(-1, 1000, false)]
    [InlineData(61125, 1000, false, 0)] // buffer unavailable
    [InlineData(61125, 1000, false, 2934047)] // last byte of the slot is uncommitted
    public void MemoryTelemetryUsesNativeDistanceAndMatchesUdpChannelOrder(
        int positionIndex, int groups, bool hasPosition, int committedBytes = 12582912)
    {
        const ulong imageBase = 0x10000000;
        const ulong pool = imageBase + 0x1cf62d0;
        var memory = new Memory();
        foreach (var (address, size) in new (ulong, int)[]
        {
            (imageBase + 0x1d61938, 8), (pool, 0xc8), (imageBase + 0x1c9df60, 8),
            (0x40000, 0x2a0), (0x70000, 0x900), (0x80000, 0xe0), (0x90000, 0x80),
            (0xa0000, 0x1744), (0xb0000, 0xb28), (0xc0000, 0x284), (0xd0000, 0x2b4),
            (0xe0000, 0x30), (0xf0000, 0x60), (0x100000, 0x50)
        })
            memory.Blocks[address] = new byte[size];

        void Single(ulong block, int offset, float value) => memory.Put32(block, offset, BitConverter.SingleToInt32Bits(value));
        memory.Put64(0x20000, 0x48, 0x70000);
        memory.Put64(imageBase + 0x1d61938, 0, 0x70000);
        memory.Put64(0x70000, 0x4e8, 0x80000);
        memory.Put64(0x80000, 0xa0, 0x90000);
        memory.Put64(0x90000, 0x38, 0x80000);
        memory.Put64(0x90000, 0x70, 0xa0000);
        memory.Put64(0x90000, 0x28, 0xf0000);
        memory.Put64(0xf0000, 0x58, 0x100000);
        memory.Put32(0x100000, 0x48, positionIndex);
        memory.Put64(pool, 0x10, 0x110000);
        memory.Put64(pool, 0x40, 0x110000);
        memory.Put32(pool, 0x48, committedBytes);
        memory.Put32(pool, 0xc4, groups);
        memory.Put64(0xa0000, 0, imageBase + 0x1744518);
        memory.Put64(0xa0000, 0x80, 0x90000);
        memory.Put64(0xa0000, 0xa0, 0xb0000);
        memory.Put64(0xa0000, 0xa8, 0xd0000);
        memory.Put64(0xb0000, 0x30, 0xc0000);
        memory.Put64(0xb0000, 0x60, 0xe0000);
        memory.Put32(0xb0000, 0x1b8, 3);
        memory.Put32(0xb0000, 0xb24, 7);
        // Populate even out-of-range slots so a missing check cannot pass by
        // accidentally catching an unmapped read in the test fixture.
        var slot = (ulong)(0x110000L + positionIndex * 0x30L);
        memory.Blocks[slot] = new byte[0x30];
        Single(slot, 0xc, 830);
        Single(slot, 0x1c, -20);
        Single(slot, 0x2c, 9);
        Single(0xa0000, 0x1398, 890);
        Single(0xa0000, 0x13b8, 80);
        Single(0xb0000, 0x180, 0.5f);
        Single(0xb0000, 0x178, 0.75f);
        Single(0xb0000, 0x1c4, MathF.Tau * 100);
        Single(0x40000, 0x29c, 2.5f);
        Single(0x80000, 0x88, -5);
        for (var corner = 0; corner < 4; ++corner)
        {
            Single(0xc0000, 0x2c + corner * 0x70, corner + 1);
            Single(0xd0000, 0x5c + corner * 0xb0, 1);
            Single(0xd0000, 0x60 + corner * 0xb0, corner + 4);
            Single(0xd0000, 0xa0 + corner * 0xb0, corner + 10);
            Single(0xc0000, 0x1c0 + corner * 0x40, 0.5f);
            Single(0xe0000, 0x20 + corner * 4, 4 + corner * 2);
        }
        var session = new WrcGenerationsSessionSnapshot("stage", "Harju", "Puma", "WRC", false, 0, 0)
        {
            StageAddress = 0x40000,
            NativeResult = new(0x70000, 0x80000, false, false, false, false, false)
        };
        var frame = Assert.IsType<WrcGenerationsMemoryFrame>(WrcGenerationsSessionMemory.ReadTelemetry(memory.Read, imageBase, session));
        Assert.Equal(-5, frame.Data.LapDistance);
        Assert.Equal(2500, frame.Data.TrackLength);
        Assert.Equal(hasPosition ? (830f, -20f, 9f) : (0f, 0f, 0f), (frame.Data.PosX, frame.Data.PosY, frame.Data.PosZ));
        using var reader = new WrcGenerationsGameDataReader();
        reader.ProcessMemoryFrame(session, frame);
        Assert.Equal(GameState.RaceBegin, reader.GameState);
        Assert.True(GamePacenoteSourcePolicy.AllowsLivePlayback(new WrcGenerations(), reader.GameState));
        Assert.Equal(14.4f, frame.Data.Speed, 3);
        Assert.Equal(12, frame.Data.SpeedRearLeft);
        Assert.Equal(7, frame.Data.SuspensionRearRight);
        Assert.Equal(5, frame.Data.SuspensionSpeedFrontRight);
        Assert.Equal(6000, frame.Data.RPM, 2);
        Assert.Equal(2, frame.Data.Gear);
        Assert.Equal(-0.5f, frame.Data.Steering);
        Assert.Equal(0.75f, frame.Data.HandBrake);
        Assert.Null(frame.FinishTime);
        if (hasPosition)
        {
            memory.Blocks.Remove(slot);
            var missing = Assert.IsType<WrcGenerationsMemoryFrame>(
                WrcGenerationsSessionMemory.ReadTelemetry(memory.Read, imageBase, session));
            Assert.Equal(0f, missing.Data.PosX);
            Assert.Equal(frame.Data.LapDistance, missing.Data.LapDistance);
        }
        memory.Put64(0xa0000, 0x80, 0x90008);
        Assert.Null(WrcGenerationsSessionMemory.ReadTelemetry(memory.Read, imageBase, session));
    }

    [Theory]
    [InlineData(3, 7, 2, 6)]
    [InlineData(3, 0, 0, 0)]
    [InlineData(3, 22, 0, 0)]
    [InlineData(8, 7, 0, 6)]
    public void GearDisplayLimitsDoNotRejectStageProgress(int current, int count, int gear, int max)
    {
        var drive = new byte[0xb28];
        BinaryPrimitives.WriteInt32LittleEndian(drive.AsSpan(0x1b8), current);
        BinaryPrimitives.WriteInt32LittleEndian(drive.AsSpan(0xb24), count);
        var frame = WrcGenerationsVehicleTelemetry.Decode(new byte[0x1744], drive, new byte[0x284],
            new byte[0x2b4], new byte[0x30], [], 187.65f, 1001f);
        Assert.True(frame.HasValue);
        Assert.Equal(187.65f, frame.Value.LapDistance);
        Assert.Equal(1001000f, frame.Value.TrackLength);
        Assert.Equal(gear, frame.Value.Gear);
        Assert.Equal(max, frame.Value.MaxGears);
    }

    [Fact]
    public void MemoryFramesDriveLifecycleAndFinishWithOfficialPenaltyWithoutUdp()
    {
        long now = 0;
        using var reader = new WrcGenerationsGameDataReader(() => now);
        var session = new WrcGenerationsSessionSnapshot("stage", "Harju", "Puma", "WRC", false, 0, 0);
        var finishes = new List<GameStateChangeEvent>();
        reader.onGameStateChanged += e => { if (e.NewGameState == GameState.RaceEnd) finishes.Add(e); };
        void SendFrame(float seconds, float distance = 0, float? finish = null) =>
            reader.ProcessMemoryFrame(session, new(new GameData { LapTime = seconds, LapDistance = distance }, finish));
        SendFrame(0, -4);
        Assert.Equal(GameState.RaceBegin, reader.GameState);
        SendFrame(1);
        Assert.Equal(GameState.Racing, reader.GameState);
        now = 600;
        SendFrame(1);
        Assert.Equal(GameState.Paused, reader.GameState);
        SendFrame(1.5f, 25);
        Assert.Equal(GameState.Racing, reader.GameState);
        SendFrame(0, -4);
        Assert.Equal(GameState.RaceBegin, reader.GameState);
        SendFrame(1);
        session = session with { ResultReady = true, RaceMilliseconds = 2000, ResultMilliseconds = 3000 };
        SendFrame(2, 100, 2);
        SendFrame(2, 100, 2);
        var result = Assert.Single(finishes);
        Assert.Equal(3f, result.Parameters[GameStateRaceEndProperty.FINISH_TIME]);
        Assert.Equal(1f, result.Parameters[GameStateRaceEndProperty.FINISH_TIME_PANALTY]);
    }

    [Fact]
    public void SameStageRestartSkipsWelcomeAndMenuReentryPlaysItAgain()
    {
        var source = new Source();
        using var reader = new WrcGenerationsGameDataReader(source);
        var game = new WrcGenerations();
        var welcomes = new List<bool>();
        reader.onGameStateChanged += change =>
        {
            if (change.NewGameState == GameState.RaceBegin)
                welcomes.Add(ZTMZ.PacenoteTool.Core.RaceStartPlaybackPolicy.ShouldPlay(game, change, true));
        };
        var stage = source.Value! with { StageAddress = 400 };
        source.Value = stage;
        Send(reader, source, 0); Send(reader, source, 10);
        Send(reader, source, 0);
        Assert.Equal(0, reader.LastGameData.LapTime);
        Send(reader, source, 10);
        source.Value = null;
        for (int tick = 0; tick < 12; tick++) reader.CheckTelemetrySilence();
        source.Value = stage;
        Send(reader, source, 0);
        Assert.Equal(new[] { true, false, true }, welcomes);
    }

    [Fact]
    public void LeavingTheStartGridWithoutDrivingClearsThePreviousStage()
    {
        var source = new Source();
        using var reader = new WrcGenerationsGameDataReader(source);
        Send(reader, source, 0);
        Assert.Equal(GameState.RaceBegin, reader.GameState);
        source.Value = null;
        for (var i = 0; i < 12; i++) reader.CheckTelemetrySilence();
        Assert.Equal(GameState.Unknown, reader.GameState);
        Assert.Empty(reader.TrackName);
    }

    [Fact]
    public void ShiftWarningUsesSelectedCarHudConfigAndClearsWhenUnavailable()
    {
        var memory = new Memory();
        memory.Blocks[0x601f8] = new byte[8];
        memory.Put32(0x601f8, 0, 8500);
        memory.Put32(0x601f8, 4, 7500);
        var snapshot = WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog());
        Assert.Equal(7500f, snapshot!.ShiftWarningRpm);
        long now = 0;
        var source = new Source { Value = snapshot };
        using var reader = new WrcGenerationsGameDataReader(source, () => now);
        Send(reader, source, 10);
        Assert.True(reader.CurrentGameData.ShiftLightsRPMValid);
        Assert.Equal(7500, reader.CurrentGameData.ShiftLightsRPMEnd);
        source.Value = snapshot with { ShiftWarningRpm = null };
        now = 1000;
        Send(reader, source, 11);
        Assert.False(reader.CurrentGameData.ShiftLightsRPMValid);
        memory.Put32(0x601f8, 4, 9000);
        Assert.Null(WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog())!.ShiftWarningRpm);
    }

    [Fact]
    public async Task MetadataFailureRetriesAfterBackoffAndRecoversWithoutGameRestart()
    {
        long now = 0;
        using var reader = new WrcGenerationsGameDataReader(() => now);
        var attempts = 0;
        var source = new Source();
        IWrcGenerationsSessionSource Create()
        {
            if (++attempts == 1) throw new IOException("Scene still loading");
            return source;
        }
        await reader.DiscoverMetadataAsync(Create);
        await reader.DiscoverMetadataAsync(Create);
        Assert.Equal(1, attempts);
        Assert.Equal(GameState.Unknown, reader.GameState);
        now = 5000;
        await reader.DiscoverMetadataAsync(Create);
        Send(reader, source, 11);
        Assert.Equal(2, attempts);
        Assert.NotEmpty(reader.TrackName);
        await reader.DiscoverMetadataAsync(Create);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void HandBrakeMemoryRequiresMatchingPlayerAndReciprocalOwnership()
    {
        var memory = new Memory();
        foreach (var (address, size) in new (ulong, int)[] {
            (0x11d61938, 8), (0x70000, 0x900), (0x80000, 0xe0),
            (0x90000, 0x80), (0xa0000, 0xb0), (0xb0000, 0x190) })
            memory.Blocks[address] = new byte[size];
        memory.Put64(0x20000, 0x48, 0x70000);
        memory.Put64(0x11d61938, 0, 0x70000);
        memory.Put32(0x20000, 0x12d0, 7);
        // Player mapping in the fixture is 1; timer 0 is deliberately missing.
        memory.Put64(0x70000, 0x4f0, 0x80000);
        memory.Put64(0x80000, 0xa0, 0x90000);
        memory.Put64(0x90000, 0x38, 0x80000);
        memory.Put64(0x90000, 0x70, 0xa0000);
        memory.Put64(0xa0000, 0xa0, 0xb0000);
        memory.Put32(0xb0000, 0x178, BitConverter.SingleToInt32Bits(0.8f));
        Assert.Equal(0.8f, WrcGenerationsSessionMemory.ReadHandBrake(memory.Read, 0x10000000));
        memory.Put32(0xb0000, 0x178, BitConverter.SingleToInt32Bits(float.NaN));
        Assert.Null(WrcGenerationsSessionMemory.ReadHandBrake(memory.Read, 0x10000000));
        memory.Put32(0xb0000, 0x178, 0);
        memory.Put64(0x90000, 0x38, 0x80010);
        Assert.Null(WrcGenerationsSessionMemory.ReadHandBrake(memory.Read, 0x10000000));
        memory.Put64(0x90000, 0x38, 0x80000);
        byte[] Torn(ulong address, int size)
        {
            var bytes = memory.Read(address, size);
            if (address == 0xb0178) memory.Put64(0x70000, 0x4f0, 0);
            return bytes;
        }
        Assert.Null(WrcGenerationsSessionMemory.ReadHandBrake(Torn, 0x10000000));
    }
    private static WrcGenerationsSessionCatalog Catalog() => new(
        new byte[4].Concat(Encoding.Unicode.GetBytes("Finland\0Harju\0Ford Puma Rally1\0Reverse\0")).ToArray(),
        "LocalesId = {\n CAR_FORD = 2,\n}",
        "Ford =\n{\n Name = LocalesId.CAR_FORD,\n Category = WrcChampionships.WRC,\n Wheels = { \"ignore\" },\n}");

    [Fact]
    public void NativeFailureIsDecodedDespiteZeroResultTimesAndRequiresOwnership()
    {
        var memory = ResultMemory();
        var result = WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog());
        Assert.True(result!.NativeResult!.Retired);
        Assert.False(result.ResultReady);
        Assert.Equal(0, result.RaceMilliseconds);
        memory.Put64(0x90000, 0x38, 0x80010);
        Assert.Null(WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog())!.NativeResult);
    }

    [Fact]
    public void NativeFailureRejectsTornFlagsAndUnverifiedPlayerSelection()
    {
        var memory = ResultMemory();
        byte[] Torn(ulong address, int size)
        {
            var data = memory.Read(address, size);
            if (address == 0x8009c) memory.Blocks[0x80000][0x9f] = 0;
            return data;
        }
        Assert.Null(WrcGenerationsSessionMemory.Decode(Torn, 0x10000000, Catalog())!.NativeResult);
        memory = ResultMemory();
        memory.Put32(0x20000, 0x12d0, 5);
        Assert.Null(WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog())!.NativeResult);
    }

    [Fact]
    public void FailedProfileIsNotNormalEvenIfItContainsPositiveTimes()
    {
        var memory = ResultMemory();
        memory.Put32(0x30000, 0x210 + 0x19c, 10000);
        memory.Put32(0x30000, 0x210 + 0x1a0, 10000);
        Assert.False(WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog())!.ResultReady);
    }

    [Fact]
    public void NativeFailureUsesPlayerMappedTimerInModeSeven()
    {
        var memory = ResultMemory();
        memory.Put32(0x20000, 0x12d0, 7);
        memory.Put64(0x70000, 0x4e8, 0);
        memory.Put64(0x70000, 0x4f0, 0x80000);
        Assert.True(WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog())!.NativeResult!.Retired);
    }

    private static Memory ResultMemory()
    {
        var memory = new Memory();
        foreach (var (address, size) in new (ulong, int)[] {
            (0x11d61938, 8), (0x70000, 0x900), (0x80000, 0xe0), (0x90000, 0x80) })
            memory.Blocks[address] = new byte[size];
        memory.Put64(0x20000, 0x48, 0x70000);
        memory.Put64(0x11d61938, 0, 0x70000);
        memory.Put64(0x70000, 0x4e8, 0x80000);
        memory.Put64(0x80000, 0xa0, 0x90000);
        memory.Put64(0x90000, 0x38, 0x80000);
        memory.Blocks[0x80000][0x9c] = memory.Blocks[0x80000][0x9d] = memory.Blocks[0x80000][0x9f] = 1;
        memory.Put32(0x30000, 0x210 + 0x19c, 0);
        memory.Put32(0x30000, 0x210 + 0x1a0, 0);
        memory.Blocks[0x30000][0x210 + 0x1a5] = 1;
        return memory;
    }

    [Fact]
    public void InstalledNamesAndCategoryAreReadWithoutEvaluatingLua()
    {
        var catalog = Catalog();
        Assert.Equal("Ford Puma Rally1", catalog.Name(2));
        Assert.Equal("WRC", catalog.Class(2));
        Assert.Empty(catalog.Name(-1)); Assert.Empty(catalog.Name(50000));
        Assert.Throws<InvalidDataException>(() => new WrcGenerationsSessionCatalog(new byte[5], "", ""));
    }

    private sealed class Memory
    {
        internal readonly Dictionary<ulong, byte[]> Blocks = new()
        {
            [0x11c61660] = new byte[8], [0x20000] = new byte[0x1381],
            [0x30000] = new byte[0x420], [0x40000] = new byte[0x20],
            [0x50000] = new byte[0x18], [0x60000] = new byte[0x20]
        };
        internal Memory()
        {
            Put64(0x11c61660, 0, 0x20000);
            Put64(0x20000, 0xd50, 0x40000); Put64(0x20000, 0xd58, 0x50000);
            Put64(0x20000, 0x1378, 0x30000); Put32(0x20000, 0x1374, 2);
            Blocks[0x20000][0x1380] = 1; // Player 0 maps to the second profile.
            Put64(0x30000, 0x210 + 0x30, 0x60000);
            Put32(0x40000, 8, 7); Put32(0x40000, 0xc, 1);
            Put32(0x50000, 8, 7); Put32(0x50000, 0x10, 0);
            Put32(0x60000, 0x14, 2);
            Put32(0x30000, 0x210 + 0x19c, 379457); Put32(0x30000, 0x210 + 0x1a0, 399457);
            Blocks[0x30000][0x210 + 0x1a4] = 1;
        }
        internal void Put32(ulong p, int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(Blocks[p].AsSpan(offset), value);
        internal void Put64(ulong p, int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(Blocks[p].AsSpan(offset), value);
        internal byte[] Read(ulong p, int size)
        {
            foreach (var (address, bytes) in Blocks)
                if (p >= address && p - address + (ulong)size <= (ulong)bytes.Length)
                    return bytes.AsSpan((int)(p - address), size).ToArray();
            throw new IOException("unmapped");
        }
    }

    [Fact]
    public void DecodesPlayerMappingAndPenaltyInclusiveResult()
    {
        var memory = new Memory();
        var session = WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog());
        Assert.NotNull(session);
        Assert.Equal("Finland - Harju", session.Track);
        Assert.Equal("Ford Puma Rally1", session.Car);
        Assert.True(session.ResultReady);
        Assert.Equal(20000, session.ResultMilliseconds - session.RaceMilliseconds);
    }

    [Fact]
    public void SessionUsesLiveProfileCountAndTreatsStageAndRallyIdsAsIdentifiers()
    {
        var memory = new Memory();
        memory.Blocks[0x30000] = new byte[65 * 0x210];
        memory.Put32(0x20000, 0x1374, 65);
        memory.Blocks[0x20000][0x1380] = 64;
        memory.Put64(0x30000, 64 * 0x210 + 0x30, 0x60000);
        memory.Put32(0x40000, 8, 129);
        memory.Put32(0x50000, 8, 130);
        var session = WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog());
        Assert.Equal("Finland - Harju", session?.Track);

        byte[] Shrinking(ulong p, int size) =>
            p == 0x21374 ? BitConverter.GetBytes(64) : memory.Read(p, size);
        Assert.Null(WrcGenerationsSessionMemory.Decode(Shrinking, 0x10000000, Catalog()));
        memory.Put32(0x20000, 0x1374, 64);
        Assert.Null(WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog()));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(129)]
    public void DecodesLivePenaltyAndRejectsReplacedRace(int lapCount)
    {
        var memory = new Memory();
        foreach (var (address, size) in new (ulong, int)[] {
            (0x11d61938, 8), (0x11bbf030, 8), (0x70000, 0x900),
            (0x80000, 0xe0), (0x190000, 0x250), (0xa0000, 0x300), (0xb0000, 128) })
            memory.Blocks[address] = new byte[size];
        memory.Put64(0x20000, 0x48, 0x70000);
        memory.Put64(0x11d61938, 0, 0x70000);
        memory.Put64(0x11bbf030, 0, 0xb0000);
        memory.Put64(0x70000, 0x4e8, 0x80000);
        memory.Put64(0x70000, 0x898, 0xa0000);
        memory.Put32(0x80000, 0x3c, lapCount);
        // Only the last lap is mapped in this fixture.
        memory.Put64(0x80000, 0x40, 0x190000UL - (ulong)(lapCount - 1) * 0x250);
        void Protected(ulong block, int offset, uint index, int value)
        {
            memory.Put32(block, offset + 8, (int)index);
            var mask = unchecked(((uint)(block + (ulong)offset + 8) + index) * 0x159a55e5u + 0x159ae628u);
            memory.Put32(0xb0000, (int)index * 4, unchecked((int)((uint)value ^ (mask == 0 ? 0xb10be924u : mask))));
        }
        Protected(0x190000, 0x10, 1, 1000);
        Protected(0x190000, 0x20, 2, 0);
        Protected(0xa0000, 0x2f0, 3, 49530);
        Protected(0x80000, 0xc8, 4, 10000);
        var session = WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog());
        Assert.Equal(new WrcGenerationsTimingSnapshot(0x80000, 48530, 10000), session!.Timing);
        memory.Put64(0x11d61938, 0, 0);
        session = WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog());
        Assert.NotNull(session);
        Assert.Null(session.Timing);
    }

    [Fact]
    public void LivePenaltyIsCumulativeAndDoesNotDriveLifecycle()
    {
        long now = 0;
        var source = new Source();
        source.Value = source.Value! with { Timing = new(1, 10000, 10000) };
        var reader = new WrcGenerationsGameDataReader(source, () => now);
        var reported = new List<float>();
        reader.onNewGameData += (_, current) => reported.Add(current.LapTime);
        Send(reader, source, 10);
        Assert.Equal(20f, reader.CurrentGameData.LapTime);
        Assert.Equal(20f, ZTMZ.PacenoteTool.Core.ZTMZPacenoteTool.CreateReplayDetailsPerTime(reader.CurrentGameData, true).time);
        now = 250;
        source.Value = source.Value! with { Timing = new(1, 10250, 10000) };
        Send(reader, source, 10.25f);
        Assert.Equal(20.25f, reader.CurrentGameData.LapTime);
        Assert.Equal(GameState.Racing, reader.GameState);
        now = 1000;
        source.Value = source.Value! with { Timing = new(1, 10250, 20000) };
        Send(reader, source, 10.25f);
        Assert.Equal(GameState.Paused, reader.GameState);
        Assert.Equal(30.25f, reported[^1]);
        now = 1250;
        source.Value = source.Value! with { Timing = null };
        Send(reader, source, 10.5f);
        Assert.Equal(30.5f, reported[^1]);
        Send(reader, source, 0);
        Send(reader, source, 0.25f);
        Assert.Equal(0.25f, reported[^1]);
    }

    [Fact]
    public void ReplaySamplingUsesElapsedTimeRatherThanSampleCountAfterPenaltyJump()
    {
        Assert.True(ZTMZ.PacenoteTool.Core.ZTMZPacenoteTool.IsReplaySampleDue(30, 10, 100));
        Assert.False(ZTMZ.PacenoteTool.Core.ZTMZPacenoteTool.IsReplaySampleDue(30.01f, 30, 100));
        Assert.True(ZTMZ.PacenoteTool.Core.ZTMZPacenoteTool.IsReplaySampleDue(30.11f, 30, 100));
    }

    [Fact]
    public void OfficialFinishDoesNotAddLivePenaltyTwice()
    {
        var source = new Source();
        source.Value = source.Value! with { Timing = new(1, 379000, 20000) };
        var reader = new WrcGenerationsGameDataReader(source);
        Send(reader, source, 379);
        source.Value = source.Value! with { ResultReady = true, RaceMilliseconds = 379457, ResultMilliseconds = 399457 };
        Send(reader, source, 379.457f, true);
        Assert.Equal(GameState.RaceEnd, reader.GameState);
        Assert.Equal(399.457f, reader.CurrentGameData.LapTime);
        Send(reader, source, 379.457f, true);
        Assert.Equal(399.457f, reader.CurrentGameData.LapTime);
    }

    [Fact]
    public void LongTelemetrySilencePreservesSessionAndPenaltyUntilResume()
    {
        var source = new Source();
        source.Value = source.Value! with { Timing = new(1, 10000, 10000) };
        var reader = new WrcGenerationsGameDataReader(source);
        var transitions = new List<GameState>();
        reader.onGameStateChanged += e => transitions.Add(e.NewGameState);
        Send(reader, source, 10); Send(reader, source, 10.1f);
        for (var second = 0; second < 120; second++) reader.CheckTelemetrySilence();
        Assert.Equal(GameState.Paused, reader.GameState);
        Assert.Equal(20.1f, reader.CurrentGameData.LapTime);
        Assert.Equal("Finland - Harju", reader.TrackName);
        Send(reader, source, 10.2f);
        Assert.Equal(GameState.Racing, reader.GameState);
        Assert.Equal(20.2f, reader.CurrentGameData.LapTime);
        Assert.Equal(new[] { GameState.AdHocRaceBegin, GameState.Racing, GameState.Paused, GameState.Racing }, transitions);
        Send(reader, source, 0);
        Assert.Equal(GameState.RaceBegin, reader.GameState);
        Assert.Equal(0f, reader.CurrentGameData.LapTime);
    }

    [Fact]
    public void TelemetrySilenceDoesNotOverwriteConfirmedFinish()
    {
        var source = new Source();
        var reader = new WrcGenerationsGameDataReader(source);
        Send(reader, source, 100);
        source.Value = source.Value! with { ResultReady = true, RaceMilliseconds = 379457, ResultMilliseconds = 399457 };
        Send(reader, source, 379.457f, true);
        for (var second = 0; second < 120; second++) reader.CheckTelemetrySilence();
        Assert.Equal(GameState.RaceEnd, reader.GameState);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExitingSilentSessionNeverPublishesNormalFinish(bool changedScene)
    {
        var source = new Source();
        source.Value = source.Value! with { Timing = new(1, 10000, 10000) };
        var reader = new WrcGenerationsGameDataReader(source);
        var finishes = 0;
        reader.onGameStateChanged += e => { if (e.NewGameState == GameState.RaceEnd) finishes++; };
        Send(reader, source, 10); Send(reader, source, 10.1f);
        reader.CheckTelemetrySilence(); reader.CheckTelemetrySilence();
        Assert.Equal(GameState.Paused, reader.GameState);
        source.Value = changedScene ? source.Value with { Identity = "other-stage" } : null;
        for (var second = 0; second < 12; second++) reader.CheckTelemetrySilence();
        Assert.Equal(GameState.Unknown, reader.GameState);
        Assert.Equal(0, finishes);
    }

    [Fact]
    public void RejectsInvalidPlayerIndexAndChangingScene()
    {
        var memory = new Memory();
        memory.Blocks[0x20000][0x1380] = 2;
        Assert.Null(WrcGenerationsSessionMemory.Decode(memory.Read, 0x10000000, Catalog()));
        memory.Blocks[0x20000][0x1380] = 1;
        byte[] Changing(ulong p, int size)
        {
            if (p == 0x20000 + 0xd50) return new byte[8];
            return memory.Read(p, size);
        }
        Assert.Null(WrcGenerationsSessionMemory.Decode(Changing, 0x10000000, Catalog()));
    }

    private sealed class Source : IWrcGenerationsSessionSource
    {
        internal WrcGenerationsSessionSnapshot? Value = new("stage:car", "Finland - Harju", "Ford Puma Rally1", "WRC", false, 0, 0);
        public WrcGenerationsSessionSnapshot? Read() => Value;
        public void Dispose() { }
    }

    private static void Send(WrcGenerationsGameDataReader reader, Source source, float time, bool finish = false)
    {
        if (source.Read() is not { } snapshot) return;
        var data = new GameData { LapTime = time, LapDistance = time > 0 ? 100 : -1 };
        reader.ProcessMemoryFrame(snapshot, new(data, finish ? time : null));
    }

    [Fact]
    public void IdentityIsReadyBeforeLateAttachmentAndChangesReprepare()
    {
        var source = new Source();
        var reader = new WrcGenerationsGameDataReader(source, () => 1000);
        var tracks = new List<string>();
        reader.onGameStateChanged += e => { if (e.NewGameState == GameState.AdHocRaceBegin) tracks.Add(reader.TrackName); };
        Send(reader, source, 10);
        source.Value = source.Value! with { Identity = "different", Track = "Finland - Reverse" };
        Send(reader, source, 0); Send(reader, source, 10);
        Assert.Contains("Finland - Harju", tracks);
        Assert.Equal("Finland - Reverse", reader.TrackName);
    }

    [Fact]
    public void WaitsForStageIdentityBeforePreparingALateAttachment()
    {
        long now = 0;
        var source = new Source { Value = null };
        var reader = new WrcGenerationsGameDataReader(source, () => now);
        var tracks = new List<string>();
        reader.onGameStateChanged += e => { if (e.NewGameState == GameState.AdHocRaceBegin) tracks.Add(reader.TrackName); };
        Send(reader, source, 10); Send(reader, source, 11);
        source.Value = new("new", "Finland - Harju", "Puma", "WRC", false, 0, 0);
        now = 1000;
        Send(reader, source, 12);
        Assert.Equal(new[] { "Finland - Harju" }, tracks);
    }

    [Fact]
    public async Task WaitsForCurrentResultAndPublishesTotalOnlyOnce()
    {
        var source = new Source();
        var reader = new WrcGenerationsGameDataReader(source);
        var completion = new TaskCompletionSource<GameStateChangeEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        reader.onGameStateChanged += e => { if (e.NewGameState == GameState.RaceEnd) { count++; completion.TrySetResult(e); } };
        Send(reader, source, 100);
        Send(reader, source, 379.457f, true);
        Assert.False(completion.Task.IsCompleted);
        source.Value = source.Value! with { ResultReady = true, RaceMilliseconds = 379457, ResultMilliseconds = 399457 };
        var result = await completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(399.457f, result.Parameters[GameStateRaceEndProperty.FINISH_TIME]);
        Assert.Equal(20f, result.Parameters[GameStateRaceEndProperty.FINISH_TIME_PANALTY]);
        Send(reader, source, 379.457f, true);
        Assert.Equal(1, count);
        Assert.Equal(399.457f, reader.CurrentGameData.LapTime);
    }

    [Fact]
    public async Task RestartCancelsPendingFinishAndRejectsPreviousResult()
    {
        var source = new Source();
        var reader = new WrcGenerationsGameDataReader(source);
        var finishes = 0;
        reader.onGameStateChanged += e => { if (e.NewGameState == GameState.RaceEnd) finishes++; };
        Send(reader, source, 100); Send(reader, source, 379.457f, true);
        source.Value = source.Value! with { ResultReady = true, RaceMilliseconds = 379457, ResultMilliseconds = 399457 };
        Send(reader, source, 0);
        await Task.Delay(150);
        Assert.Equal(0, finishes);
        Assert.Equal(GameState.RaceBegin, reader.GameState);
    }

    [Fact]
    public async Task HistoricalSameTimeResultIsNotTreatedAsCurrent()
    {
        var source = new Source { Value = new("stage:car", "Harju", "Puma", "WRC", true, 379457, 399457) };
        var reader = new WrcGenerationsGameDataReader(source);
        var completion = new TaskCompletionSource<GameStateChangeEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.onGameStateChanged += e => { if (e.NewGameState == GameState.RaceEnd) completion.TrySetResult(e); };
        Send(reader, source, 100); Send(reader, source, 379.457f, true);
        var result = await completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(379.457f, result.Parameters[GameStateRaceEndProperty.FINISH_TIME]);
        Assert.False(result.Parameters.ContainsKey(GameStateRaceEndProperty.FINISH_TIME_PANALTY));
    }
}
