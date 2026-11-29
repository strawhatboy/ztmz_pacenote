using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace ZTMZ.PacenoteTool.Base.Game;

public static class GameProviderFiles
{
    public static string GetDirectory(Assembly assembly)
    {
        // Managed providers carry their support files beside their DLL.
        if (RuntimeFeature.IsDynamicCodeSupported &&
            Path.GetDirectoryName(assembly.Location) is { Length: > 0 } providerDirectory)
        {
            return providerDirectory;
        }

        // NativeAOT embeds the provider while publishing its files under games.
        return Path.Combine(AppContext.BaseDirectory, Constants.PATH_GAMES);
    }
}
