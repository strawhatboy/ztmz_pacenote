#nullable enable
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using NLog;

namespace ZTMZ.PacenoteTool.Base.Game;

/// <summary>Only readers that need Windows process access opt in. No game memory is read here.</summary>
public abstract class ProcessGamePrerequisites : IGamePrerequisiteChecker
{
    private static readonly Logger Log = LogManager.GetCurrentClassLogger();
    private readonly object gate = new();
    private Failure? previous;
    private long nextProbe;
    protected virtual bool Optional => false;
    protected virtual bool QueryRequired => true;
    protected virtual (int Pid, bool Unsupported)? ReaderFailure(IGame game) => null;

    public PrerequisitesCheckResult CheckPrerequisites(IGame game) =>
        CheckAccess(game) ?? CheckConfiguration(game);

    protected virtual PrerequisitesCheckResult CheckConfiguration(IGame game) =>
        new() { Code = PrerequisitesCheckResultCode.OK, RepairAvailable = false };

    public virtual void ForceFix(IGame game) { }

    public PrerequisitesCheckResult? CheckAccess(IGame game, bool allowCached = false)
    {
        if (!OperatingSystem.IsWindows() || game is null) return null;
        lock (gate)
        {
            var running = game.IsRunning && !string.IsNullOrWhiteSpace(game.Executable);
            if (running && allowCached && Environment.TickCount64 < nextProbe) return previous?.Result();
            Failure? failure = null;
            try
            {
                if (running) failure = Probe(game);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException)
            {
                Log.Debug(ex, "Game process unavailable during access check for {0}", game.Name);
            }
            nextProbe = running ? Environment.TickCount64 + 1000 : 0;
            if (previous != failure)
            {
                if (failure != null) Log.Warn("{0} telemetry: {1}", game.Name, failure);
                else Log.Info("{0} process warning cleared for PID {1}", game.Name, previous?.Pid);
                previous = failure;
            }
            return failure?.Result();
        }
    }

    internal sealed record Failure(int Pid, PrerequisitesCheckResultCode Code, int? Win32Error,
        bool? GameElevated, bool? ToolElevated)
    {
        internal PrerequisitesCheckResult Result() => new() { Code = Code, IsOK = false, RepairAvailable = false };
    }

    internal static Failure? Classify(int pid, int error, bool optional, bool? gameElevated, bool? toolElevated)
    {
        if (error != 5) return null; // ERROR_ACCESS_DENIED. An exited game is not a permission problem.
        var elevated = gameElevated == true && toolElevated == false;
        var code = optional
            ? elevated ? PrerequisitesCheckResultCode.OPTIONAL_GAME_ELEVATED : PrerequisitesCheckResultCode.OPTIONAL_GAME_ACCESS_DENIED
            : elevated ? PrerequisitesCheckResultCode.GAME_ELEVATED : PrerequisitesCheckResultCode.GAME_ACCESS_DENIED;
        return new(pid, code, error, gameElevated, toolElevated);
    }

    private const uint VmRead = 0x10, QueryLimitedInformation = 0x1000;

    [SupportedOSPlatform("windows")]
    internal virtual Failure? Probe(IGame game)
    {
        var processes = Process.GetProcessesByName(game.Executable);
        try
        {
            if (processes.Length != 1) return null;
            var pid = processes[0].Id;
            var reader = ReaderFailure(game);
            if (reader?.Pid == pid && reader.Value.Unsupported)
                return new(pid, PrerequisitesCheckResultCode.GAME_VERSION_UNSUPPORTED, null, null, null);
            // A real reader failure (e.g. querying MainModule) can require more rights than VM_READ.
            if (reader?.Pid != pid)
            {
                using var handle = OpenProcess(VmRead | (QueryRequired ? QueryLimitedInformation : 0), false, pid);
                var error = Marshal.GetLastWin32Error();
                if (!handle.IsInvalid || error != 5) return null;
            }
            return Classify(pid, 5, Optional, ReadElevation(pid), ReadElevation(Environment.ProcessId));
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    [SupportedOSPlatform("windows")]
    internal static bool? ReadElevation(int pid)
    {
        using var process = OpenProcess(QueryLimitedInformation, false, pid);
        if (process.IsInvalid || !OpenProcessToken(process, 8 /* TOKEN_QUERY */, out var token)) return null;
        using (token)
            return GetTokenInformation(token, 20 /* TokenElevation */, out var value, sizeof(int), out _)
                ? value != 0 : null;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("advapi32.dll")]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll")]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int type, out int value, int size, out int length);
}
