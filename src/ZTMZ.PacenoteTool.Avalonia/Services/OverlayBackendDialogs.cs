using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Avalonia.Services;

internal static class OverlayBackendDialogs
{
    public static async Task<bool> ConfirmAsync(Func<bool> isCurrent)
        => await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (!isCurrent()) return false;
            var text = I18NLoader.Instance;
            var dialog = FaContentDialogFactory.Create(new FAContentDialog
            {
                Title = text["overlayBackend.warningTitle"],
                Content = new TextBlock
                {
                    Text = text["overlayBackend.warningBody"],
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 520
                },
                PrimaryButtonText = text["overlayBackend.warningEnable"],
                CloseButtonText = text["overlayBackend.warningKeepWindow"],
                DefaultButton = FAContentDialogButton.Close
            });
            return await dialog.ShowAsync() == FAContentDialogResult.Primary;
        });
}
