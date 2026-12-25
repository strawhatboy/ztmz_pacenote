using System.Text.Json;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.WebDashboard;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;

namespace ZTMZ.PacenoteTool.Tests.WpfGUI;

public class DiagnosticsViewTest
{
    [Theory]
    [InlineData("zh-cn", "端口未打开")]
    [InlineData("en-us", "Port Not Open")]
    public void PortNotOpenUsesLocalizedTitle(string language, string expected)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(LanguageFolder, language + ".json")));
        Assert.Equal(expected, Resolve(file, DiagnosticsViewVM.PrerequisiteLabelKey("PORT_NOT_OPEN")));
    }

    [Fact]
    public void AllDiagnosticCodesHaveLabelsInEachShippedLanguage()
    {
        var setup = Enum.GetNames<PrerequisitesCheckResultCode>().Select(DiagnosticsViewVM.PrerequisiteLabelKey).ToArray();
        var dashboard = Enum.GetNames<WebDashboardServerState>().Select(DiagnosticsViewVM.DashboardLabelKey).ToArray();
        var failed = DiagnosticsViewVM.PrerequisiteLabelKey("Exception");
        Assert.Equal("diagnostics.setupCheckFailed", failed);
        Assert.Equal(failed, DiagnosticsViewVM.PrerequisiteLabelKey("UNRECOGNIZED_CODE"));
        Assert.DoesNotContain(failed, setup);
        Assert.DoesNotContain("diagnostics.gameStateUnknown", dashboard);
        var access = new[] { "normal", "how", "help", "continue", "restart", "failed", "update" }.Select(key => "gameAccess." + key);
        var keys = setup.Concat(dashboard).Concat(access).Append(failed).Append(DiagnosticsViewVM.PrerequisiteLabelKey("NotSelected"));
        var languages = Directory.GetFiles(LanguageFolder, "??-??.json");
        Assert.NotEmpty(languages);
        foreach (var language in languages)
        {
            using var file = JsonDocument.Parse(File.ReadAllText(language));
            foreach (var key in keys)
                Assert.False(string.IsNullOrWhiteSpace(Resolve(file, key)), $"{language} lacks {key}");
        }
    }

    private static string LanguageFolder => Path.Combine(AppContext.BaseDirectory, "lang");

    private static string? Resolve(JsonDocument file, string key) =>
        key.Split('.').Aggregate(file.RootElement, (value, part) => value.GetProperty(part)).GetString();
}
