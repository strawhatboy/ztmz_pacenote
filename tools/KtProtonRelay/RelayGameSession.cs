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
    private readonly Wrc7MemorySession? wrc7;
    private readonly Wrc9MemorySession? wrc9;
    private readonly WrcGenerationsMemorySession? generations;
    private readonly Wrc7LiveSession? live7;
    private readonly Wrc9LiveSession? live9;
    private readonly WrcGenerationsLiveSession? liveGenerations;

    private RelayGameSession(KtProtonGame game, Process process, IReadOnlySet<string> vocabulary, Action<KtProtonMessage> send)
    {
        this.game = game;
        this.process = process;
        directory = Path.GetDirectoryName(process.MainModule?.FileName) ?? throw new IOException("Game executable unavailable.");
        void Publish(LivePacenoteEvent note) => send(new("pacenote") { Pacenote = note });
        try
        {
            if (game == KtProtonGame.Wrc7)
            {
                wrc7 = new(process);
                live7 = new(process.Id, wrc7.Pacenotes, vocabulary, wrc7.ReadPacenoteModes, Publish);
            }
            else if (game == KtProtonGame.Wrc9)
            {
                wrc9 = new(process);
                live9 = new(process.Id, wrc9.Pacenotes, vocabulary, Publish);
            }
            else
            {
                // Generations' read-only metadata is optional. Its hash gate must
                // not disable the independently verified FMOD bridge or UDP data.
                try { generations = new(process); }
                catch (Exception error) when (error is IOException or NotSupportedException or System.ComponentModel.Win32Exception)
                { Console.Error.WriteLine(error.Message); }
                liveGenerations = new(process.Id, directory, Publish, tokenVocabulary: vocabulary);
            }
        }
        catch { Dispose(); throw; }
    }

    public static async Task<RelayGameSession> OpenAsync(KtProtonGame game, Process process,
        IReadOnlySet<string> vocabulary, Action<KtProtonMessage> send, CancellationToken token)
    {
        while (!process.HasExited)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var modules = process.Modules.Cast<ProcessModule>().Select(module => module.ModuleName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var fmod = game == KtProtonGame.Wrc7 ? "fmodstudio64.dll" : "fmodstudio.dll";
                if (modules.Contains(fmod) && (game == KtProtonGame.Generations || modules.Contains("physx64_s.dll")))
                    return new(game, process, vocabulary, send);
            }
            catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode is 299 or 6 or 87) { }
            send(new("status") { Detail = "waiting-for-game" });
            await Task.Delay(500, token);
            process.Refresh();
        }
        throw new IOException($"{game.Executable} exited before its modules became ready.");
    }

    public bool Connected => live7?.Connected == true || live9?.Connected == true || liveGenerations?.Connected == true;
    public Task Ready => live7?.Ready.Task ?? live9?.Ready.Task ?? liveGenerations!.Ready.Task;
    public KtProtonMessage Read()
    {
        var error = live7?.Error ?? live9?.Error ?? liveGenerations?.Error;
        if (error is not null) throw new IOException(error);
        if (wrc7 is not null) return new("snapshot") { Snapshot = wrc7.Read() };
        if (wrc9 is not null) return new("snapshot") { Wrc9Snapshot = wrc9.Read() };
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
        if (game == KtProtonGame.Wrc7) { _ = Wrc7MemorySession.Verify(process); return; }
        if (game == KtProtonGame.Wrc9) { _ = Wrc9MemorySession.Verify(process); return; }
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
