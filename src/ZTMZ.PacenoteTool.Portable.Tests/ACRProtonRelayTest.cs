using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using System.Text;
using Xunit;
using ZTMZ.PacenoteTool.AC;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class ACRProtonRelayTest
{
    [Fact]
    public async Task ProtocolReadsFragmentedFramesWithoutMergingThem()
    {
        using var written = new MemoryStream();
        await ACRRelayProtocol.WriteAsync(written, new("hello") { Token = "test" }, default);
        await ACRRelayProtocol.WriteAsync(written, new("status") { Status = "ready" }, default);
        using var stream = new FragmentedReadStream(written.ToArray(), 2);
        Assert.Equal("test", (await ACRRelayProtocol.ReadAsync(stream, default)).Token);
        Assert.Equal("ready", (await ACRRelayProtocol.ReadAsync(stream, default)).Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1048577)]
    public async Task InvalidLengthIsRejectedBeforeAllocatingPayload(int length)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, length);
        await Assert.ThrowsAsync<InvalidDataException>(() => ACRRelayProtocol.ReadAsync(new MemoryStream(header), default));
    }

    [Fact]
    public async Task OldPartialProtocolAndTruncatedFramesAreRejected()
    {
        using var old = new MemoryStream();
        await ACRRelayProtocol.WriteAsync(old, new("hello") { Version = 1 }, default);
        old.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => ACRRelayProtocol.ReadAsync(old, default));
        using var truncated = new MemoryStream(old.ToArray()[..^1]);
        await Assert.ThrowsAsync<EndOfStreamException>(() => ACRRelayProtocol.ReadAsync(truncated, default));
    }

    [Fact]
    public async Task SharedReaderOutputsSurviveTransportAndApplyWithCompleteTelemetryAndEvents()
    {
        var source = new FakeReader();
        var messages = new List<ACRRelayMessage>();
        var forwarding = new ACRRelayReaderSession(source, messages.Add);
        var damage = ACRCarDamage.Create([new("Engine", 30, 100, 3, 3), new("GearBox", 100, 100, 0, 0)]);
        var data = new GameData
        {
            Speed = 100, RPM = 6500, HandBrake = .75f, HandBrakeValid = true,
            ShiftLightsRPMStart = 6000, ShiftLightsRPMEnd = 7000, ShiftLightsRPMValid = true,
            MaxGears = 6, IdleRPM = 1000, SpeedFrontLeft = 98, CarDamage = damage,
            ForceFeedback = ForceFeedbackTelemetrySnapshot.FromNormalizedOutput("ACR", -.4f)
        };
        var note = new LivePacenoteEvent { Id = "welcome", SystemSoundToken = "start", StageId = "stage", DisplayGroupId = "group",
            Record = new PacenoteRecord { Pacenotes = [new() { Note = "3_left" }] } };
        source.CurrentGameData = data;
        source.EmitNote(note); // Metadata is needed even before the first frame.
        source.EmitData(data);
        source.EmitState(new() { NewGameState = GameState.RaceBegin, Parameters = new() { [GameStateRaceBeginProperty.IS_REPLAY] = true } });
        source.EmitState(new() { NewGameState = GameState.RaceEnd, Parameters = new() { [GameStateRaceEndProperty.FINISH_STATE] = GameStateRaceEnd.Retired } });
        source.EmitDamage(new() { DamageType = CarDamage.Collision, Parameters = new() { [CarDamageConstants.SEVERITY] = 1 } });
        source.EmitReset();
        forwarding.Dispose();
        var count = messages.Count;
        source.EmitReset();
        Assert.Equal(count, messages.Count);

        var receiver = new ACRProtonGameDataReader();
        var states = new List<GameStateChangeEvent>();
        CarDamageEvent? collision = null;
        var resets = 0;
        receiver.onGameStateChanged += states.Add;
        receiver.onCarDamaged += value => collision = value;
        receiver.onCarReset += () => resets++;
        receiver.onLivePacenote += value =>
        {
            Assert.Equal("Wales Cwmbiga", receiver.TrackName);
            Assert.Equal(note.SystemSoundToken, value.SystemSoundToken);
            Assert.Equal("3_left", value.Record.Pacenotes.Single().Note);
            Assert.Equal("group", value.DisplayGroupId);
        };
        foreach (var message in messages) receiver.Apply(await RoundTrip(message));
        var actual = receiver.CurrentGameData;
        Assert.Equal(.75f, actual.HandBrake);
        Assert.True(actual.HandBrakeValid);
        Assert.Equal(6000, actual.ShiftLightsRPMStart);
        Assert.Equal(7000, actual.ShiftLightsRPMEnd);
        Assert.True(actual.ShiftLightsRPMValid);
        Assert.Equal(6, actual.MaxGears);
        Assert.Equal(1000, actual.IdleRPM);
        Assert.Equal(98, actual.SpeedFrontLeft);
        Assert.Equal(data.ForceFeedback, actual.ForceFeedback);
        Assert.True(actual.CarDamage.Dashboard.IsAvailable);
        Assert.Equal(3, actual.CarDamage.Dashboard.EngineSeverity);
        Assert.Equal(damage.Components, actual.CarDamage.Components);
        Assert.True(Assert.IsType<bool>(states[0].Parameters[GameStateRaceBeginProperty.IS_REPLAY]));
        Assert.Equal(GameStateRaceEnd.Retired, Assert.IsType<GameStateRaceEnd>(states[1].Parameters[GameStateRaceEndProperty.FINISH_STATE]));
        Assert.True(CarDamageSystemSoundResolver.TryResolve(collision!, out _));
        Assert.Equal(1, resets);
        source.EmitAvailability(false);
        receiver.Apply(await RoundTrip(new("availability") { Available = false }));
        Assert.Null(receiver.CurrentGameData.CarDamage);
        Assert.False(receiver.CurrentGameData.HandBrakeValid);
        Assert.Null(receiver.LastGameData.CarDamage);
        Assert.Empty(receiver.TrackName);
        Assert.Empty(receiver.CarName);
    }

    [Fact]
    public async Task ListenerAuthenticatesReplacesDisconnectedSessionsAndStopsWithAnIdleClient()
    {
        var game = new ACRally();
        var receiver = new ACRProtonGameDataReader();
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        receiver.onNewGameData += (_, _) => received.TrySetResult();
        Assert.True(receiver.Initialize(game));
        var endpoint = ACRProtonBridgeRuntime.GetEndpoint()!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            using (var rejected = new TcpClient())
            {
                await rejected.ConnectAsync(IPAddress.Loopback, endpoint.Port, timeout.Token);
                await ACRRelayProtocol.WriteAsync(rejected.GetStream(), new("hello") { Token = "incorrect" }, timeout.Token);
                Assert.Equal(0, await rejected.GetStream().ReadAsync(new byte[1], timeout.Token));
            }
            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, endpoint.Port, timeout.Token);
                await ACRRelayProtocol.WriteAsync(client.GetStream(), new("hello") { Token = endpoint.Token }, timeout.Token);
                Assert.Equal("configure", (await ACRRelayProtocol.ReadAsync(client.GetStream(), timeout.Token)).Kind);
                await ACRRelayProtocol.WriteAsync(client.GetStream(), new("snapshot") { Snapshot = new(new() { HandBrakeValid = true }, "track", "car", "class") }, timeout.Token);
                await received.Task.WaitAsync(timeout.Token);
                if (attempt == 1)
                {
                    await Task.Run(() => receiver.Uninitialize(game)).WaitAsync(TimeSpan.FromSeconds(3));
                    Assert.Equal(0, await client.GetStream().ReadAsync(new byte[1], timeout.Token));
                }
                received = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            Assert.Null(ACRProtonBridgeRuntime.GetEndpoint());
            Assert.False(receiver.CurrentGameData.HandBrakeValid);
            Assert.Equal(string.Empty, receiver.TrackName);
        }
        finally { receiver.Uninitialize(game); }
    }

    private static async Task<ACRRelayMessage> RoundTrip(ACRRelayMessage message)
    {
        using var stream = new MemoryStream();
        await ACRRelayProtocol.WriteAsync(stream, message, default);
        stream.Position = 0;
        return await ACRRelayProtocol.ReadAsync(stream, default);
    }

    [Theory]
    [InlineData("ACR", "acr.exe")]
    [InlineData("acr", "GameThread")]
    public void LocatorFindsAcrExecutableCaseInsensitivelyAndProtonFromParent(string gameDirectory, string threadName)
    {
        var root = Path.Combine(Path.GetTempPath(), "ztmz-acr-proc-" + Guid.NewGuid().ToString("N"));
        var gameRoot = Path.Combine(root, "steamapps", "common", "Assetto Corsa Rally");
        var executable = Path.Combine(gameRoot, gameDirectory, "Binaries", "Win64", "ACR.exe");
        var protonRoot = Path.Combine(root, "steamapps", "common", "Proton Test");
        var proton = Path.Combine(protonRoot, "proton");
        var compatData = Path.Combine(root, "steamapps", "compatdata", "3917090");
        var process = Path.Combine(root, "4242");
        var protonProcess = Path.Combine(root, "4241");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
            Directory.CreateDirectory(protonRoot);
            Directory.CreateDirectory(compatData);
            Directory.CreateDirectory(process);
            Directory.CreateDirectory(protonProcess);
            File.WriteAllText(executable, string.Empty);
            File.WriteAllText(proton, string.Empty);
            File.WriteAllText(Path.Combine(process, "comm"), threadName + "\n");
            File.WriteAllBytes(Path.Combine(process, "cmdline"),
                Encoding.UTF8.GetBytes("Z:\\not-a-linux-path\\ACR.exe\0"));
            File.WriteAllBytes(Path.Combine(process, "environ"), Encoding.UTF8.GetBytes(string.Join('\0',
                "STEAM_COMPAT_APP_ID=3917090",
                $"STEAM_COMPAT_INSTALL_PATH={gameRoot}",
                $"STEAM_COMPAT_DATA_PATH={compatData}") + "\0"));
            File.WriteAllText(Path.Combine(process, "status"), "Name:\tacr.exe\nPPid:\t4241\n");
            File.WriteAllBytes(Path.Combine(protonProcess, "cmdline"),
                Encoding.UTF8.GetBytes("python3\0" + proton + "\0run\0"));
            File.WriteAllText(Path.Combine(protonProcess, "status"), "Name:\tpython3\nPPid:\t1\n");

            var result = ACRProtonProcessLocator.Find(root);

            Assert.NotNull(result);
            Assert.Equal(4242, result.ProcessId);
            Assert.Equal(executable, result.ExecutablePath);
            Assert.Equal(proton, result.ProtonPath);
            Assert.Equal(compatData, result.CompatDataPath);

            File.WriteAllText(Path.Combine(process, "comm"), "python3");
            File.WriteAllText(Path.Combine(process, "cmdline"), $"python3\0{proton}\0run\0ACR.exe\0");
            Assert.Null(ACRProtonProcessLocator.Find(root));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void LocatorRejectsAcrProcessFromAnotherSteamApplication()
    {
        var root = Path.Combine(Path.GetTempPath(), "ztmz-acr-proc-" + Guid.NewGuid().ToString("N"));
        var process = Path.Combine(root, "4242");
        try
        {
            Directory.CreateDirectory(process);
            File.WriteAllText(Path.Combine(process, "comm"), "acr.exe\n");
            File.WriteAllBytes(Path.Combine(process, "cmdline"), Encoding.UTF8.GetBytes("acr.exe\0"));
            File.WriteAllBytes(Path.Combine(process, "environ"),
                Encoding.UTF8.GetBytes("STEAM_COMPAT_APP_ID=123456\0"));

            Assert.Null(ACRProtonProcessLocator.Find(root));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void AcrProviderExposesSteamIdentity()
    {
        var game = new ACRally();

        Assert.Equal((uint)3917090, ((ZTMZ.PacenoteTool.Base.Game.ISteamGameIdentity)game).SteamApplicationId);
    }

    private sealed class FakeReader : IGameDataReader, IGameLivePacenoteSource
    {
        public GameState GameState { get; set; }
        public GameData LastGameData { get; set; }
        public GameData CurrentGameData { get; set; }
        public string TrackName => "Wales Cwmbiga";
        public string CarName => "Lancia Delta";
        public string CarClass => "Evo";
        public event Action<GameData, GameData>? onNewGameData;
        public event Action<bool>? onGameDataAvailabilityChanged;
        public event Action<GameStateChangeEvent>? onGameStateChanged;
        public event Action<CarDamageEvent>? onCarDamaged;
        public event Action? onCarReset;
        public event Action<LivePacenoteEvent>? onLivePacenote;
        public bool Initialize(IGame game) => true;
        public void Uninitialize(IGame game) { }
        public void EmitData(GameData data) { CurrentGameData = data; onNewGameData?.Invoke(default, data); }
        public void EmitState(GameStateChangeEvent state) => onGameStateChanged?.Invoke(state);
        public void EmitDamage(CarDamageEvent damage) => onCarDamaged?.Invoke(damage);
        public void EmitReset() => onCarReset?.Invoke();
        public void EmitNote(LivePacenoteEvent note) => onLivePacenote?.Invoke(note);
        public void EmitAvailability(bool value) => onGameDataAvailabilityChanged?.Invoke(value);
    }

    private sealed class FragmentedReadStream(byte[] data, int maximumReadSize) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            return base.ReadAsync(buffer[..Math.Min(buffer.Length, maximumReadSize)], cancellationToken);
        }
    }
}
