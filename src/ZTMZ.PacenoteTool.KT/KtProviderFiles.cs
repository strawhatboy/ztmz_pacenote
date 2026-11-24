namespace ZTMZ.PacenoteTool.KT;

internal static class KtProviderFiles
{
    // Managed plug-ins sit beside their bundles. The NativeAOT host embeds the
    // provider and publishes those same bundles in its games directory.
    internal static string DirectoryPath { get; } =
        Path.GetDirectoryName(typeof(KtProviderFiles).Assembly.Location)
        ?? Path.Combine(AppContext.BaseDirectory, "games");
}
