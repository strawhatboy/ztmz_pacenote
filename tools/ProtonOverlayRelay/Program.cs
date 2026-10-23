using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Platform.Windows.NativeOverlay;

if (!OperatingSystem.IsWindows() || args.Length != 3 || !int.TryParse(args[1], out var port)) return 64;
var game = new uint[] { 690790, 621830, 1267540, 1953520 }.Select(ProtonOverlayProtocol.GetGame).SingleOrDefault(g => g?.Id == args[0]);
if (game is null) return 64; // Never accept an arbitrary process or EA WRC.
var candidates = Process.GetProcessesByName(game.Executable);
if (candidates.Length != 1) { foreach (var item in candidates) item.Dispose(); return 1; }
using var process = candidates[0];
using var connection = new TcpClient { NoDelay = true };
using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
await connection.ConnectAsync(IPAddress.Loopback, port, startup.Token);
var stream = connection.GetStream();
await ProtonOverlayProtocol.WriteAsync(stream, new("hello") { Token = args[2] }, startup.Token);
var renderer = new InGameOverlayConnection(new InGameOverlayControlClient(process), () =>
{
    process.Refresh();
    if (process.HasExited) throw new InvalidOperationException("The game exited while waiting for its window.");
    return GameWindow.Find(process.Id);
}, Console.WriteLine);
try
{
    while (!process.HasExited)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var request = await ProtonOverlayProtocol.ReadAsync(stream, deadline.Token);
        try
        {
            InGameOverlayStatus status;
            switch (request.Command)
            {
                case "start":
                    process.Refresh();
                    if (!process.Modules.Cast<ProcessModule>().Any(m => m.ModuleName.Equals("ztmz_dashboard_overlay.dll", StringComparison.OrdinalIgnoreCase)))
                        await InGameOverlayLoader.LoadAsync(process, Path.Combine(AppContext.BaseDirectory, "ztmz_dashboard_overlay.dll"));
                    status = await renderer.StartAsync(request.Port, deadline.Token);
                    break;
                case "status":
                    status = await renderer.QueryAsync(deadline.Token);
                    break;
                case "stop":
                    status = await renderer.StopAsync(deadline.Token);
                    break;
                default: throw new InvalidDataException("Unknown overlay command.");
            }
            await ProtonOverlayProtocol.WriteAsync(stream, new(request.Command)
            { Started = status.Started, Rendering = renderer.IsRendering(status),
              Frames = status.SubmittedFrames, Window = status.Window,
              RenderError = string.IsNullOrEmpty(status.RenderError) ? renderer.WaitingDiagnostic : status.RenderError }, deadline.Token);
            if (request.Command == "stop") break;
        }
        catch (Exception error)
        {
            await ProtonOverlayProtocol.WriteAsync(stream, new(request.Command) { Error = error.Message }, deadline.Token);
            break;
        }
    }
}
catch (Exception error) when (error is IOException or OperationCanceledException) { Console.Error.WriteLine(error.Message); }
finally
{
    // Host shutdown/crash must not leave a drawing DLL behind.
    if (renderer.NeedsStop && !process.HasExited)
        try { await renderer.StopAsync(); } catch (Exception error) { Console.Error.WriteLine("Overlay Stop failed: " + error.Message); }
}
return 0;

static class GameWindow
{
    public static ulong Find(int pid)
    {
        nint best = 0;
        long area = 0;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner == pid && IsWindowVisible(window) && GetClientRect(window, out var bounds))
            {
                long size = (long)bounds.Right * bounds.Bottom;
                if (size > area) { area = size; best = window; }
            }
            return true;
        }, 0);
        return (ulong)best;
    }
    private delegate bool Callback(nint window, nint data);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(Callback callback, nint data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rect rect);
}
