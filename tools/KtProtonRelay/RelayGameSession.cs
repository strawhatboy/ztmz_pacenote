using System.Diagnostics;
using System.Runtime.Versioning;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.KT;

[SupportedOSPlatform("windows")]
internal sealed class RelayGameSession : IDisposable
{
    private readonly KtProtonGame game;
    private readonly Process process;
    private readonly string directory;
    private readonly Action<KtProtonMessage> send;
    private readonly object connectionGate = new();
    private object? reportedConnection;
    private KtVoiceFailure reportedFailure;
    private KtVoiceFailure VoiceFailure => live7?.Failure ?? live9?.Failure ?? liveGenerations?.Failure
        ?? wrc7?.VoiceFailure ?? wrc9?.VoiceFailure ?? KtVoiceFailure.None;
    private readonly Wrc7GameSession? wrc7;
    private readonly Wrc9GameSession? wrc9;
    private readonly WrcGenerationsMemorySession? generations;
    private readonly Wrc7LiveSession? live7;
    private readonly Wrc9LiveSession? live9;
    private readonly WrcGenerationsLiveSession? liveGenerations;

    private RelayGameSession(KtProtonGame game, Process process, IReadOnlySet<string> vocabulary, Action<KtProtonMessage> send)
    {
        this.game = game;
        this.process = process;
        directory = Path.GetDirectoryName(process.MainModule?.FileName) ?? throw new IOException("Game executable unavailable.");
        this.send = send;
        try
        {
            if (game == KtProtonGame.Wrc7)
            {
                wrc7 = new(process);
                if (wrc7.LiveAudioSupported) live7 = new(process.Id, wrc7.Pacenotes, vocabulary, wrc7.ReadPacenoteModes, Publish);
            }
            else if (game == KtProtonGame.Wrc9)
            {
                wrc9 = new(process);
                if (wrc9.LiveAudioSupported) live9 = new(process.Id, wrc9.Pacenotes, vocabulary, Publish);
            }
            else
            {
                // Generations can still use FMOD and UDP without memory telemetry.
                try { generations = new(process); }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or System.ComponentModel.Win32Exception)
                { Console.Error.WriteLine(error.Message); }
                liveGenerations = new(process.Id, directory, Publish, tokenVocabulary: vocabulary);
            }
        }
        catch { Dispose(); throw; }
    }

    public static async Task<RelayGameSession> OpenAsync(KtProtonGame game, Process process,
        IReadOnlySet<string> vocabulary, Action<KtProtonMessage> send, CancellationToken token)
    {
        bool? voice = null;
        while (!process.HasExited)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var modules = process.Modules.Cast<ProcessModule>().Select(module => module.ModuleName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (KtGameStartup.CanOpen(game, modules, () => voice ??= KtGameImage.Inspect(process, game).LiveAudio))
                    return new(game, process, vocabulary, send);
            }
            catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode is 299 or 6 or 87) { }
            send(new("status") { Detail = "waiting-for-game" });
            await Task.Delay(500, token);
            process.Refresh();
        }
        throw new IOException($"{game.Executable} exited before its modules became ready.");
    }

    private object? ConnectionId => live7?.ConnectionId ?? live9?.ConnectionId ?? liveGenerations?.ConnectionId;
    public bool Connected => ConnectionId != null;
    // The first valid call may arrive between two telemetry polls. Publish
    // the connection before the call, even if the game has no telemetry.
    private void Publish(LivePacenoteEvent note)
    {
        lock (connectionGate)
        {
            if (ConnectionId is not { } current) return;
            PublishConnection(current, false);
            send(new("pacenote") { Pacenote = note });
        }
    }

    public void ReportConnection(bool ready = false)
    {
        lock (connectionGate) PublishConnection(ConnectionId, ready);
    }

    private void PublishConnection(object? current, bool ready)
    {
        var failure = VoiceFailure;
        if (reportedConnection == current && reportedFailure == failure && !ready) return;
        reportedFailure = failure;
        reportedConnection = current;
        send(new("status") { Connected = current != null, Detail = ready ? "ready" : null,
            VoiceUnavailable = failure != KtVoiceFailure.None, VoiceFailure = failure,
            TelemetryUnavailable = wrc7?.HasTelemetry == false || wrc9?.HasTelemetry == false ||
                (game == KtProtonGame.Generations && generations == null) });
    }

    public Task Ready => live7?.Ready.Task ?? live9?.Ready.Task ?? liveGenerations?.Ready.Task
        ?? Task.FromException(new NotSupportedException("Live pacenotes unavailable."));
    public KtProtonMessage Read()
    {
        if (wrc7 is not null) return new("snapshot")
            { Snapshot = wrc7.Read() };
        if (wrc9 is not null) return new("snapshot")
            { Wrc9Snapshot = wrc9.Read() };
        var snapshot = generations?.Read();
        var timer = snapshot?.VehicleTimerAddress;
        return new("snapshot") { Generations = new(snapshot,
            snapshot is null ? null : generations?.ReadHandBrake(),
            timer is { } damageTimer ? generations?.ReadDamage(damageTimer) : null,
            timer is { } hybridTimer ? generations?.ReadHybrid(hybridTimer) : null)
            { Telemetry = snapshot is null ? null : generations?.ReadTelemetry(snapshot) } };
    }

    public void VerifyInjection()
    {
        if (VoiceFailure != KtVoiceFailure.None)
            throw new NotSupportedException("Live pacenotes unavailable.");
        if (game == KtProtonGame.Wrc7 || game == KtProtonGame.Wrc9)
        {
            if ((live7 is null && live9 is null) || !KtGameImage.Inspect(process, game).LiveAudio)
                throw new NotSupportedException($"Live pacenotes unavailable for this version of {game.Executable}.");
            return;
        }
        var version = FileVersionInfo.GetVersionInfo(Path.Combine(directory, "fmodstudio.dll"));
        if (!WrcGenerationsIntegrationProvider.IsVerifiedFmodVersion(version.FileMajorPart, version.FileMinorPart,
                version.FileBuildPart, version.FilePrivatePart))
            throw new NotSupportedException("WRC Generations FMOD build is not verified for injection.");
    }

    public void Dispose()
    {
        live7?.Dispose(); live9?.Dispose(); liveGenerations?.Dispose();
        wrc7?.Dispose(); wrc9?.Dispose(); generations?.Dispose();
    }
}
