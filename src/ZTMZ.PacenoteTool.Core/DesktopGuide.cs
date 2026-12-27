#nullable enable

using System;
using System.IO;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Core;

public static class DesktopGuide
{
    public static string GetPath(string? cultureName)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Assets", "Guide");
        var chinese = Path.Combine(directory, "zh-cn.html");
        return string.Equals(cultureName, "zh-cn", StringComparison.OrdinalIgnoreCase) && File.Exists(chinese)
            ? chinese
            : Path.Combine(directory, I18NLoader.FallbackCultureName + ".html");
    }
}
