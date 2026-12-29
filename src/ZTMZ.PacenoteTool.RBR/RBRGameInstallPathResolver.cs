using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using Microsoft.Win32;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.RBR;

internal enum RBRInstallationPathSource
{
    None,
    ConfiguredExecutable,
    Detected,
    Registry
}

internal static class RBRGameInstallPathResolver
{
    private const string RegistryPath = @"Software\Wow6432Node\Rallysimfans RBR";
    private const string Launcher = "RSFLauncher.exe";

    private static readonly string[] SupportedExecutableNames =
    [
        "RichardBurnsRally_SSE.exe",
        "RichardBurnsRally.exe"
    ];

    internal static bool IsGameExecutable(string? name) =>
        Array.Exists(SupportedExecutableNames, exe => string.Equals(exe, name, StringComparison.OrdinalIgnoreCase));

    public static bool TryResolveRoot(
        IGame game,
        out string rootDirectory,
        out RBRInstallationPathSource source)
    {
        game.GameConfigurations.TryGetValue(RBRGameInstallationConfig.Name, out var configuration);
        return TryResolveRoot(configuration as RBRGameInstallationConfig, out rootDirectory, out source);
    }

    public static bool TryResolveRoot(
        RBRGameInstallationConfig? configuration,
        out string rootDirectory,
        out RBRInstallationPathSource source) =>
        TryResolveRoot(configuration, RunningPaths, RegistryPaths, out rootDirectory, out source);

    internal static bool TryResolveRoot(
        RBRGameInstallationConfig? configuration,
        Func<string, IEnumerable<string>> runningPaths,
        Func<(string? InstallPath, string? InstallDir)> registryPaths,
        out string rootDirectory,
        out RBRInstallationPathSource source)
    {
        if (TryGetConfiguredRoot(configuration?.ExecutablePath, out rootDirectory))
        {
            source = RBRInstallationPathSource.ConfiguredExecutable;
            return true;
        }

        // A moved installation can leave a fully functional older copy in the registry.
        // Resolve the game before the launcher. Keep this session's discovery for
        // setup on exit, without changing the player's explicit executable setting.
        source = RBRInstallationPathSource.Detected;
        var running = RunningRoot(SupportedExecutableNames, runningPaths) ?? RunningRoot([Launcher], runningPaths);
        if (!string.IsNullOrEmpty(running))
        {
            rootDirectory = running;
            if (configuration != null) configuration.DetectedRoot = running;
            return true;
        }
        if (running == null)
        {
            if (TryGetInstallDirectory(configuration?.DetectedRoot, out rootDirectory)) return true;
            var registry = registryPaths();
            if (TryGetInstallDirectory(registry.InstallPath, out rootDirectory) ||
                TryGetInstallDirectory(registry.InstallDir, out rootDirectory))
            {
                source = RBRInstallationPathSource.Registry;
                return true;
            }
        }

        rootDirectory = string.Empty;
        source = RBRInstallationPathSource.None;
        return false;
    }

    public static bool TryGetConfiguredRoot(string? executablePath, out string rootDirectory)
    {
        rootDirectory = string.Empty;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        try
        {
            var fullPath = Path.GetFullPath(executablePath.Trim());
            if (!File.Exists(fullPath)) return false;
            if (string.Equals(Path.GetFileName(fullPath), Launcher, StringComparison.OrdinalIgnoreCase))
                return TryGetInstallDirectory(Path.GetDirectoryName(fullPath), out rootDirectory);
            if (!IsGameExecutable(Path.GetFileName(fullPath)))
            {
                return false;
            }

            rootDirectory = Path.GetDirectoryName(fullPath) ?? string.Empty;
            return !string.IsNullOrWhiteSpace(rootDirectory);
        }
        catch (Exception)
        {
            return false;
        }
    }

    // null = no matching process, empty = conflicting installations, do not
    // silently configure one of them or an unrelated registry folder.
    private static string? RunningRoot(string[] executableNames, Func<string, IEnumerable<string>> runningPaths)
    {
        string? found = null;
        foreach (var name in executableNames)
        {
            foreach (var path in runningPaths(name))
            {
                if (!string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase) ||
                    !TryGetConfiguredRoot(path, out var root)) continue;
                if (name != Launcher && !File.Exists(Path.Combine(root, Launcher)) &&
                    !File.Exists(Path.Combine(root, "RallySimFans.ini")) &&
                    !File.Exists(Path.Combine(root, "Plugins", "RallySimFans.hu.dll")) &&
                    !File.Exists(Path.Combine(root, "rsfdata", "RallySimFans.hu.dll"))) continue;
                if (found != null && !string.Equals(found, root, StringComparison.OrdinalIgnoreCase))
                    return string.Empty;
                found = root;
            }
        }
        return found;
    }

    private static IEnumerable<string> RunningPaths(string name)
    {
        Process[] processes;
        try { processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name)); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            yield break;
        }

        try
        {
            foreach (var process in processes)
            {
                string? path;
                try { path = process.MainModule?.FileName; }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
                {
                    // The process may have exited during detection.
                    continue;
                }
                if (path != null) yield return path;
            }
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static bool TryGetInstallDirectory(string? candidate, out string rootDirectory)
    {
        rootDirectory = string.Empty;
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        var path = candidate.Trim().Trim('"');
        if (!Path.IsPathFullyQualified(path)) return false;
        foreach (var name in SupportedExecutableNames)
        {
            if (TryGetConfiguredRoot(Path.Combine(path, name), out rootDirectory)) return true;
        }
        return false;
    }

    private static (string? InstallPath, string? InstallDir) RegistryPaths()
    {
        if (!OperatingSystem.IsWindows()) return default;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RegistryPath);
            return (key?.GetValue("InstallPath") as string, key?.GetValue("InstallDir") as string);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return default;
        }
    }
}
