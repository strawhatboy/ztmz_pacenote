using System;
using System.IO;
namespace ZTMZ.PacenoteTool.Base.Game;

public record ProtonGameIdentity(string Id, string Executable, uint SteamId)
{
    public bool SupportsInGameOverlay { get; init; }
    public bool MatchesExecutable(string name) => string.Equals(Path.GetFileName(name.Replace('\\', '/')), Executable, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Path.GetFileName(name.Replace('\\', '/')), Executable + ".exe", StringComparison.OrdinalIgnoreCase);
}
