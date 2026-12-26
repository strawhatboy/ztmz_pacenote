using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Linq;

namespace ZTMZ.PacenoteTool.Base;

public class WatchedProcess {
    public string Executable { set; get; }
    public string WindowName { set; get; }

    // KBytes, memory larger than this threshold will be considered as a valid process
    public int MemoryThreshold { set; get; }

    public bool MatchProcess(Process p) {
        if (p == null)
            return false;

        if (string.IsNullOrEmpty(Executable))
            return false;

        if (!string.Equals(p.ProcessName, Executable, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrEmpty(WindowName)) {
            try {
                // match the window name
                if (!p.MainWindowTitle.Contains(WindowName, StringComparison.OrdinalIgnoreCase))
                    return false;
            } catch (Exception) {
                return false;
            }
        }

        p.Refresh();
        if (MemoryThreshold > 0) {
            try {
                if (p.PrivateMemorySize64 < MemoryThreshold * 1024L) {
                    return false;
                }
            } catch (Exception) {
                return false;
            }
        }

        return true;
    }
}

public class ProcessWatcher : IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    public event Action<Process> onNewProcess;
    public event Action<string, string> onProcessExit;
    public ConcurrentDictionary<string, WatchedProcess> WatchingProcesses { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, int> RunningProcesses { get; } = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private object _session;
    private readonly int _refreshInterval;

    public ProcessWatcher(int refreshInterval = 2000) {
        _refreshInterval = refreshInterval > 0 ? refreshInterval : 2000;
    }
    public ProcessWatcher(Action<Process> newProcessHandler, Action<string, string> processExitHandler, int refreshInterval = 2000) : this(refreshInterval)
    {
        onNewProcess += newProcessHandler;
        onProcessExit += processExitHandler;
    }

    public void AddToWatch(string executable, string windowName = "", int memoryThreshold = 0)
    {
        if (string.IsNullOrEmpty(executable))
            return;

        WatchingProcesses[executable.ToLowerInvariant()] = new WatchedProcess
        {
            Executable = executable, WindowName = windowName, MemoryThreshold = memoryThreshold
        };
    }

    public Process IsWatchedProcessRunning(string executable, string windowName = "", int memoryThreshold = 0)
    {
        if (string.IsNullOrEmpty(executable) || !WatchingProcesses.TryGetValue(executable, out var watched))
            return null;

        var processes = Process.GetProcessesByName(executable);
        Process selected = null;
        try
        {
            selected = processes.FirstOrDefault(watched.MatchProcess);
            return selected;
        }
        finally
        {
            foreach (var process in processes)
                if (process != selected) process.Dispose();
        }
    }

    public void StartWatching()
    {
        var session = new object();
        lock (_lock)
        {
            if (_session != null) return;
            _session = session;
        }
        _ = WatchAsync(session);
    }

    private async Task WatchAsync(object session)
    {
        while (true)
        {
            await Task.Delay(_refreshInterval).ConfigureAwait(false);
            lock (_lock)
            {
                if (_session != session) return;
            }
            // Use the same guarded scan at startup, including after a restart with the game open.
            try { Scan(Process.GetProcesses()); }
            catch (Exception error) { Logger.Error(error, "Process watcher scan failed."); }
        }
    }

    internal void Scan(IEnumerable<Process> processes)
    {
        var matches = new Dictionary<string, List<Process>>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in processes)
        {
            var name = process.ProcessName;
            if (!WatchingProcesses.ContainsKey(name))
            {
                process.Dispose();
                continue;
            }
            if (!matches.TryGetValue(name, out var candidates)) matches.Add(name, candidates = new());
            candidates.Add(process);
        }

        foreach (var (name, watched) in WatchingProcesses)
        {
            matches.TryGetValue(name, out var candidates);
            Process selected = null;
            try
            {
                if (RunningProcesses.TryGetValue(name, out var pid))
                {
                    // A replacement can appear between scans. End the old session even when the
                    // new executable has the same name, and wait for its own window to be ready.
                    if (candidates?.Any(process => process.Id == pid) == true) continue;
                    RunningProcesses.TryRemove(name, out _);
                    try { onProcessExit?.Invoke(name, null); }
                    catch (Exception error) { Logger.Error(error, "Process exit handler failed for {0}", name); }
                }

                selected = candidates?.FirstOrDefault(watched.MatchProcess);
                if (selected == null) continue;
                var processId = selected.Id;
                onNewProcess?.Invoke(selected);
                RunningProcesses[name] = processId;
            }
            catch (Exception error)
            {
                // Do not mark it as running until the consumer has successfully handled the start.
                Logger.Error(error, "Process start failed for {0}. Will retry.", name);
            }
            finally
            {
                // A consumer can retain the selected process until its overlay is initialized.
                if (candidates != null)
                    foreach (var process in candidates)
                        if (process != selected) process.Dispose();
            }
        }
    }

    public void StopWatching()
    {
        lock (_lock) _session = null;
    }

    public void Dispose() => StopWatching();
}
