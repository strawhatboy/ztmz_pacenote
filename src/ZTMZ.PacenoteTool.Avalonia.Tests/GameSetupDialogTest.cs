using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using Xunit;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Avalonia.Tests;

public class GameSetupDialogTest
{
    [AvaloniaFact]
    public void PortMismatchKeepsDontWarnAgainAction()
    {
        var dialog = GameSetupDialogs.Create(new GameSetupPrompt("UDP mismatch", "Different port", "Configure", IsPortMismatch: true));
        Assert.False(string.IsNullOrWhiteSpace(dialog.SecondaryButtonText));
    }

    [AvaloniaFact]
    public void ConfirmationShowsDeferredActionAndDefaultsToCancel()
    {
        var dialog = GameSetupDialogs.Create(new GameSetupPrompt("Set up WRCG", "Wait for normal game exit", "Configure after game exits"));
        Assert.Equal("Configure after game exits", dialog.PrimaryButtonText);
        Assert.Equal(FAContentDialogButton.Close, dialog.DefaultButton);
        var content = Assert.IsType<TextBlock>(dialog.Content);
        Assert.Equal(TextWrapping.Wrap, content.TextWrapping);
        Assert.Contains("normal game exit", content.Text);
    }

    [AvaloniaFact]
    public void NonRepairableFailureHasNoConfigureButton()
    {
        var dialog = GameSetupDialogs.Create(new GameSetupPrompt("Configuration error", "Ambiguous settings"));
        Assert.Equal(string.Empty, dialog.PrimaryButtonText);
        Assert.Equal("Configuration error", dialog.Title);
    }
}
