using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;
using ZTMZ.PacenoteTool.Avalonia.Views.GameSettings;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Avalonia.Tests;

public class GameTelemetrySettingsTest
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyHybridGamesCollapseTheUdpEditors(bool groupUdpFields)
    {
        var config = new UdpGameConfig { IPAddress = "127.0.0.1", Port = 30000 };
        using var pane = new GameIntegrationSettingsPane(config, BuiltInGameSettingsProviders.Find(config)!, groupUdpFields);
        var root = Assert.IsType<StackPanel>(Assert.IsType<Border>(pane.Content).Child);
        var editors = root;
        if (groupUdpFields)
        {
            var udp = Assert.Single(root.Children.OfType<Expander>());
            Assert.False(udp.IsExpanded);
            editors = Assert.IsType<StackPanel>(udp.Content);
        }
        else
        {
            Assert.Empty(root.Children.OfType<Expander>());
        }
        Assert.Equal(2, editors.Children.OfType<Grid>().Count());
        Assert.Contains(root.Children.OfType<StackPanel>(), actions => actions.Children.OfType<Button>().Any());
    }
}
