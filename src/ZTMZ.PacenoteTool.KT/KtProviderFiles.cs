using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

internal static class KtProviderFiles
{
    internal static string DirectoryPath { get; } = GameProviderFiles.GetDirectory(typeof(KtProviderFiles).Assembly);
}
