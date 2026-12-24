using System.IO;
using System.Text.Json;

#if AVALONIA_UI
namespace ZTMZ.PacenoteTool.Avalonia;
#else
namespace ZTMZ.PacenoteTool.WpfGUI;
#endif

// Uses only the runtime: configuration, logging and WPF may not be usable yet.
internal sealed class StartupReport(string? path, int processId)
{
    private readonly object _gate = new();
    private string _stage = "managed_entry";
    private bool _terminal;
    private bool _ready;
    public bool IsReady { get { lock (_gate) return _ready; } }

    public void Progress(string stage) => Write("starting", stage, null);
    public void Ready() => Write("ready", "ready", null);
    public void AlreadyRunning() => Write("already_running", "already_running", null);
    public void Failed(Exception error) => Write("failed", null, error.ToString());

    private void Write(string state, string? stage, string? error)
    {
        lock (_gate)
        {
            if (_terminal) return;
            _stage = stage ?? _stage;
            _terminal = state != "starting";
            _ready = state is "ready" or "already_running";
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                // Keep startup reporting independent of reflection in NativeAOT builds.
                using (var stream = File.Create(path + ".new"))
                using (var json = new Utf8JsonWriter(stream))
                {
                    json.WriteStartObject();
                    json.WriteNumber("schemaVersion", 1);
                    json.WriteNumber("pid", processId);
                    json.WriteString("state", state);
                    json.WriteString("stage", _stage);
                    json.WriteString("timestampUtc", DateTime.UtcNow);
                    json.WriteString("error", error);
                    json.WriteEndObject();
                }
                // A reader can temporarily block the atomic rename. The ready
                // report is final, so no subsequent update can reuse its .new file.
                if (state == "ready")
                {
                    _ = PublishReadyAsync(path);
                    return;
                }
                // Failure and duplicate-instance reports may be followed immediately by exit.
                for (var attempt = 0; !TryPublish(path) && attempt < 10; attempt++)
                    System.Threading.Thread.Sleep(25);
            }
            catch (Exception) { /* Diagnostics must not prevent application startup. */ }
        }
    }

    private static bool TryPublish(string destination)
    {
        try
        {
            File.Move(destination + ".new", destination, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async System.Threading.Tasks.Task PublishReadyAsync(string destination)
    {
        // Retry off the UI thread for up to the launcher's default wait period.
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (!TryPublish(destination) && elapsed.Elapsed < TimeSpan.FromMinutes(1))
        {
            if (!File.Exists(destination + ".new")) return;
            await System.Threading.Tasks.Task.Delay(100).ConfigureAwait(false);
        }
    }
}

internal static class StartupProgress
{
    public static readonly bool HasLauncher;
    public static readonly StartupReport Report;

    static StartupProgress()
    {
        var statusPath = Environment.GetEnvironmentVariable("ZTMZ_STARTUP_STATUS");
        HasLauncher = !string.IsNullOrWhiteSpace(statusPath);
        Report = new StartupReport(statusPath, Environment.ProcessId);
    }
}
