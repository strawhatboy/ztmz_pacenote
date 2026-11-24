#nullable enable

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using ZTMZ.PacenoteTool.Avalonia.Models;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Avalonia.Views.GameSettings;

public sealed class GameResourceLinksPane : GameSettingsPane
{
    public GameResourceLinksPane(IGameWithResourceLinks game) : this(game.ResourceLinks)
    {
        if (game.ResourceCatalogGameId is null)
            return;
        AttachedToVisualTree += RefreshLinks;

        async void RefreshLinks(object? sender, VisualTreeAttachmentEventArgs args)
        {
            AttachedToVisualTree -= RefreshLinks;
            var links = await new GameModRepositoryClient().LoadResourcesAsync(game);
            if (!ReferenceEquals(links, game.ResourceLinks))
                ShowLinks(links);
        }
    }

    public GameResourceLinksPane(IReadOnlyList<GameResourceLink> links)
    {
        ShowLinks(links);
    }

    private void ShowLinks(IReadOnlyList<GameResourceLink> links)
    {
        ArgumentNullException.ThrowIfNull(links);

        var root = new StackPanel { Spacing = 4 };
        foreach (var link in links)
        {
            var text = new StackPanel { Spacing = 3 };
            text.Children.Add(new TextBlock
            {
                FontWeight = FontWeight.SemiBold,
                Text = link.GetCatalogName(I18NLoader.Instance.CurrentCultureName) ?? I18NLoader.Instance[link.LabelKey],
                TextWrapping = TextWrapping.Wrap
            });
            if (!string.IsNullOrWhiteSpace(link.DescriptionKey))
            {
                var descriptionText = I18NLoader.Instance[link.DescriptionKey];
                var description = new TextBlock
                {
                    Classes = { "setting-description" },
                    Text = descriptionText,
                    TextWrapping = TextWrapping.Wrap
                };
                ToolTip.SetTip(description, descriptionText);
                ToolTip.SetShowDelay(description, 100);
                text.Children.Add(description);
            }

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            row.Children.Add(text);
            var icon = new Material.Icons.Avalonia.MaterialIcon
            {
                Kind = Material.Icons.MaterialIconKind.OpenInNew, Width = 16, Height = 16
            };
            Grid.SetColumn(icon, 1);
            row.Children.Add(icon);
            var button = new Button
            {
                Padding = new Thickness(16, 10),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Tag = link,
                Content = row,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            if (!string.IsNullOrWhiteSpace(link.ToolTipKey))
            {
                ToolTip.SetTip(button, I18NLoader.Instance[link.ToolTipKey]);
                ToolTip.SetShowDelay(button, 100);
            }
            button.Click += OpenLink;
            root.Children.Add(button);
        }

        Content = root;
    }

    public override void InitializeWithGame(IGame game) { }

    private static async void OpenLink(object? sender, RoutedEventArgs eventArgs)
    {
        if (sender is Button { Tag: GameResourceLink link })
            await DesktopUriLauncher.TryOpenAsync(link.Uri);
    }
}
