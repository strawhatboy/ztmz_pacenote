using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using NLog;

namespace ZTMZ.PacenoteTool.Codemasters;

internal static class DirtMemoryLimits
{
    internal const int MaxReadBytes = 65536;
}

[SupportedOSPlatform("windows")]
internal sealed class DirtProcessConnection(string processName, string supportedHash) : IDisposable
{
    // The game reader serializes access, including disposal, with its polling lock.
    private readonly Logger logger = LogManager.GetCurrentClassLogger();
    private Task<Session?>? opening;
    private Session? session;
    private long nextDiscovery;
    private (int, long) rejected;
    public bool Verified => session is not null;
    public string? Error { get; private set; }

    public Session? Current()
    {
        UpdateSession();
        return session;
    }

    private void UpdateSession()
    {
        if (opening?.IsCompleted == true)
        {
            session = opening.GetAwaiter().GetResult();
            opening = null;
        }
        if (Environment.TickCount64 < nextDiscovery) return;
        nextDiscovery = Environment.TickCount64 + 5000;
        if (session?.Process.HasExited == true) { session.Dispose(); session = null; }
        if (session is null && opening is null) opening = Task.Run(Open);
    }

    private Session? Open()
    {
        Process[] processes = [];
        try
        {
            processes = Process.GetProcessesByName(processName);
            if (processes.Length != 1) return null;
            var process = processes[0];
            var identity = (process.Id, process.StartTime.ToUniversalTime().Ticks);
            if (identity == rejected) return null;
            var module = process.MainModule ?? throw new IOException("Game executable unavailable.");
            using var binary = File.OpenRead(module.FileName);
            if (Convert.ToHexString(SHA256.HashData(binary)) != supportedHash)
            {
                rejected = identity;
                Error = "Executable build not verified; memory telemetry unavailable.";
                logger.Warn("{0} memory telemetry unavailable: executable build not verified.", processName);
                return null;
            }
            Error = null;
            return new Session(Process.GetProcessById(process.Id), (ulong)module.BaseAddress.ToInt64());
        }
        catch (Exception ex) { logger.Debug(ex, "{0} telemetry discovery will retry.", processName); return null; }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    public void Dispose()
    {
        session?.Dispose();
        session = null;
        if (opening is not null)
            _ = opening.ContinueWith(task => task.GetAwaiter().GetResult()?.Dispose(), TaskScheduler.Default);
        opening = null;
    }

    internal sealed class Session : IDisposable
    {
        public Process Process { get; }
        public ulong ImageBase { get; }
        private readonly SafeProcessHandle handle;
        public Session(Process process, ulong imageBase)
        {
            Process = process;
            ImageBase = imageBase;
            handle = OpenProcess(0x1010, false, process.Id);
            if (handle.IsInvalid) { Dispose(); throw new IOException("Cannot read game process."); }
        }
        public byte[] Read(ulong address, int count)
        {
            if (address < 0x10000 || address > 0x7fffffffffff || count is < 1 or > DirtMemoryLimits.MaxReadBytes)
                throw new IOException("Invalid game telemetry address.");
            var bytes = new byte[count];
            if (!ReadProcessMemory(handle, (nint)address, bytes, (nuint)count, out var read) || read != (nuint)count)
                throw new IOException("game vehicle data unavailable.");
            return bytes;
        }
        public void Dispose() { handle.Dispose(); Process.Dispose(); }
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(SafeProcessHandle process, nint address, [Out] byte[] bytes, nuint size, out nuint read);
}
