using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.Avalonia.Services;

internal static class GameSetupDialogs
{
    internal static FAContentDialog Create(GameSetupPrompt prompt) => FaContentDialogFactory.Create(new FAContentDialog
    {
        Title = prompt.IsFailure ? $"{prompt.Title} — {I18NLoader.Instance["diagnostics.setupCheckFailed"]}" : prompt.Title,
        Content = new TextBlock { Text = prompt.Message, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 },
        PrimaryButtonText = prompt.ActionLabel ?? string.Empty,
        SecondaryButtonText = prompt.IsPortMismatch ? I18NLoader.Instance["dialog.portMismatch.ckbox_show"] : string.Empty,
        CloseButtonText = I18NLoader.Instance[prompt.ActionLabel is null ? "dialog.common.btn_ok" : "dialog.common.btn_cancel"],
        DefaultButton = FAContentDialogButton.Close
    });
    public static async Task<bool> ConfirmAsync(GameSetupPrompt prompt, Func<bool> current)
    {
        await LocalBridgeDialogs.WaitForWindowAsync();
        return await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (!current()) return false;
            var result = await Create(prompt).ShowAsync();
            if (result == FAContentDialogResult.Secondary && prompt.IsPortMismatch)
            {
                Config.Instance.WarnIfPortMismatch = false;
                Config.Instance.SaveUserConfig();
            }
            return result == FAContentDialogResult.Primary;
        });
    }
    public static async Task ShowAsync(GameSetupPrompt prompt)
    {
        await LocalBridgeDialogs.WaitForWindowAsync();
        await Dispatcher.UIThread.InvokeAsync(async () => await Create(prompt with { ActionLabel = null, IsPortMismatch = false }).ShowAsync());
    }
}
