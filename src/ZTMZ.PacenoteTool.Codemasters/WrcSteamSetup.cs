using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

internal static class WrcSteamSetup
{
    private const string AppId = "1849250";
    private const string Flag = "-fileopenlog";

    private static ProtonGameDocumentsLocator Locator()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!OperatingSystem.IsWindows()) return new(profile);
        var roots = new List<string>();
        foreach (var (key, value) in new[] {
            (@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath") })
            if (Registry.GetValue(key, value, null) is string root) roots.Add(root);
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        return new(profile, roots);
    }

    internal static string? FindPaks()
    {
        foreach (var library in Locator().FindSteamLibraries())
        {
            var apps = Path.Combine(library, "steamapps");
            var manifest = Path.Combine(apps, "appmanifest_" + AppId + ".acf");
            if (!File.Exists(manifest)) continue;
            var match = Regex.Match(File.ReadAllText(manifest), @"""installdir""\s*""([^""/\\:]+)""");
            if (!match.Success || match.Groups[1].Value is "." or "..") continue;
            var root = Path.Combine(apps, "common", match.Groups[1].Value, "WRC");
            var paks = Path.Combine(root, "Content", "Paks");
            if (File.Exists(Path.Combine(root, "Binaries", "Win64", "WRC.exe")) && Directory.Exists(paks))
                return paks;
        }
        return null;
    }

    private static bool SteamRunning()
    {
        var list = Process.GetProcessesByName("steam");
        foreach (var p in list) p.Dispose();
        return list.Length != 0;
    }

    // Track the VDF hierarchy so an identically named setting in another app cannot be edited.
    internal static string? WithLaunchOption(string text)
    {
        var tokens = Regex.Matches(text, @"""(?:\\.|[^""\\])*""|//[^\r\n]*|[{}]");
        var parents = new Stack<string>();
        string? key = null;
        bool InGame() => parents.Count >= 2 && parents.Peek() == AppId &&
            parents.ElementAt(1).Equals("apps", StringComparison.OrdinalIgnoreCase);
        foreach (Match t in tokens)
        {
            if (t.Value.StartsWith("//", StringComparison.Ordinal)) continue;
            if (t.Value == "{")
            {
                if (key == null) return null;
                parents.Push(key);
                key = null;
            }
            else if (t.Value == "}")
            {
                if (parents.Count == 0 || key != null) return null;
                if (InGame()) return text.Insert(t.Index, "\"LaunchOptions\"\t\t\"" + Flag + "\"\n");
                parents.Pop();
            }
            else if (key == null) key = t.Value[1..^1];
            else
            {
                if (InGame() && key.Equals("LaunchOptions", StringComparison.OrdinalIgnoreCase))
                {
                    var options = t.Value[1..^1];
                    if (Regex.IsMatch(options, @"(?:^|\s)-fileopenlog(?:\s|$)", RegexOptions.IgnoreCase))
                        return text;
                    // Proton wrappers may contain %command%. Append the option to the game command.
                    return text.Insert(t.Index + t.Length - 1, (options.Length == 0 ? "" : " ") + Flag);
                }
                key = null;
            }
        }
        return null;
    }

    private static IEnumerable<(string Path, string Original, string Updated)> Profiles()
    {
        foreach (var root in Locator().GetSteamRoots().Select(Path.GetFullPath).Distinct())
        {
            var userdata = Path.Combine(root, "userdata");
            if (!Directory.Exists(userdata)) continue;
            foreach (var profile in Directory.EnumerateDirectories(userdata))
            {
                var path = Path.Combine(profile, "config", "localconfig.vdf");
                if (!File.Exists(path)) continue;
                var original = File.ReadAllText(path);
                var updated = WithLaunchOption(original);
                if (updated != null) yield return (path, original, updated);
            }
        }
    }

    internal static string Check()
    {
        var profiles = Profiles().ToList();
        if (profiles.Count == 0) return "game.wrc.mods.manualOption";
        if (profiles.All(p => p.Original == p.Updated)) return "game.wrc.mods.ready";
        return SteamRunning() ? "game.wrc.mods.manualOption" : "game.wrc.mods.missingOption";
    }

    internal static void Configure()
    {
        foreach (var (path, original, updated) in Profiles().Where(p => p.Original != p.Updated))
        {
            if (SteamRunning() || File.ReadAllText(path) != original)
                throw new IOException("Steam configuration changed. Refresh and try again.");
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, updated);
                File.Replace(tmp, path, path + ".ztmz.bak");
            }
            finally { File.Delete(tmp); }
        }
    }
}
