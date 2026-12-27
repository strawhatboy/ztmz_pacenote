using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Xunit;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Tests.Core;

public class DesktopGuideTest
{
    [Fact]
    public void BothEditionsShipWithMatchingChaptersAndCurrentControlLabels()
    {
        var chinese = ReadEdition("zh-CN", "en-us");
        var english = ReadEdition("en-US", "zh-cn");
        Assert.Equal(english, chinese);
        Assert.Equal(DesktopGuide.GetPath("en-us"), DesktopGuide.GetPath("de-DE"));
    }

    private static string[] ReadEdition(string culture, string other)
    {
        var path = DesktopGuide.GetPath(culture);
        Assert.Equal(culture.ToLowerInvariant() + ".html", Path.GetFileName(path));
        var page = File.ReadAllText(path);
        Assert.Contains($"<html lang=\"{culture}\">", page);
        Assert.Contains($"href=\"{other}.html\"", page);
        Assert.Contains("<style>", page);
        Assert.Contains("<script>", page);
        Assert.DoesNotContain("src=", page);
        Assert.DoesNotContain("guide.css", page);

        string[] Find(string pattern) => Regex.Matches(page, pattern).Select(m => m.Groups[1].Value).ToArray();
        var chapters = Find("<article id=\"([^\"]+)\"");
        Assert.Contains("first-stage", chapters);
        Assert.Contains("stage", chapters);
        Assert.Equal(chapters.Length, chapters.Distinct().Count());
        foreach (var anchor in Find("href=\"#([^\"]+)\""))
            Assert.Contains(anchor, chapters.Append("top"));

        // Only UI labels use <b>. Catch a renamed setting while the guide can still be fixed.
        var directory = Path.Combine(AppContext.BaseDirectory, "lang");
        var file = Path.ChangeExtension(Path.GetFileName(path), "json");
        var resource = File.Exists(Path.Combine(directory, file))
            ? Path.Combine(directory, file)
            : Path.Combine(AppContext.BaseDirectory, "resources", "lang", file);
        var labels = JObject.Parse(File.ReadAllText(resource)).Descendants().OfType<JValue>()
            .Select(value => value.ToString()).ToHashSet();
        var controls = Find("<b>([^<]+)</b>");
        Assert.NotEmpty(controls);
        foreach (var control in controls)
            Assert.True(labels.Contains(control), $"{culture} guide refers to unknown UI label '{control}'");
        return chapters;
    }
}
