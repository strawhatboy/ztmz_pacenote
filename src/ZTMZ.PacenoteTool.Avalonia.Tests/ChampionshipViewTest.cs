using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Avalonia.Media;
using Avalonia.Styling;
using Xunit;
using ZTMZ.PacenoteTool.Avalonia.Views;
using ZTMZ.PacenoteTool.Core.Championships;

namespace ZTMZ.PacenoteTool.Avalonia.Tests;

public sealed class ChampionshipViewTest
{
    [AvaloniaFact]
    public void GalleryStarUpdatesSubscriptionAndActionTooltip()
    {
        using var model = new ChampionshipViewModel(key => key, _ => {});
        var view = new ChampionshipView(model);
        view.Resources["championship.subscribe"] = "订阅";
        view.Resources["championship.unsubscribe"] = "取消订阅";
        var gallery = view.GetLogicalDescendants().OfType<ItemsControl>()
            .First(items => items.ItemsPanel != null && items.ItemTemplate != null);
        var fixture = new ChampionshipCard(new ChampionshipChoice("test", "League", new System.Text.Json.Nodes.JsonObject()),
            "League", "", "2026", null);
        const System.Reflection.BindingFlags access = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var updateSubscription = typeof(ChampionshipCard).GetMethod("UpdateSubscription", access)!;
        typeof(ChampionshipCard).GetProperty("SaveSubscription", access)!.SetValue(fixture,
            (Action<bool>)(value => updateSubscription.Invoke(fixture, [value, false])));
        var card = gallery.ItemTemplate!.Build(fixture)!;
        card.DataContext = fixture;
        ((Grid)view.Content!).Children.Add(card);
        var window = new Window { Content = view, RequestedThemeVariant = ThemeVariant.Light };
        window.Styles.Add(new FluentAvalonia.Styling.FluentAvaloniaTheme());
        try
        {
            window.Show();
            var star = card.GetLogicalDescendants().OfType<global::Avalonia.Controls.Primitives.ToggleButton>().Single();
            Assert.Equal("☆", star.Content);
            Assert.Equal("订阅", ToolTip.GetTip(star));
            star.SetCurrentValue(global::Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
            Assert.True(fixture.IsSubscribed);
            Assert.Equal("★", star.Content);
            Assert.Equal("取消订阅", ToolTip.GetTip(star));
            star.ApplyTemplate();
            var glyph = star.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_StarGlyph");
            Assert.Equal("★", glyph.Text);
            Assert.True(Assert.IsAssignableFrom<ISolidColorBrush>(glyph.Foreground).Color.R < 128);
            window.RequestedThemeVariant = ThemeVariant.Dark;
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(Assert.IsAssignableFrom<ISolidColorBrush>(glyph.Foreground).Color.R > 128);
            Assert.True(model.IsGallery);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void NativePageLoadsWithSharedViewModelAndFourSections()
    {
        using var model = new ChampionshipViewModel(key=>key,_=>{},new ChampionshipRepository(Path.Combine(AppContext.BaseDirectory,"championship-view-test")));
        Assert.True(model.IsGallery);
        // Opening the already-selected (null) choice exercises navigation without network access.
        var card = new ChampionshipCard(new ChampionshipChoice(null, "League", new System.Text.Json.Nodes.JsonObject()), "League", "", "2026", null);
        model.OpenChampionshipCommand.Execute(card);
        Assert.True(model.IsDetail);
        model.Search = "driver";
        model.BackCommand.Execute(null);
        Assert.True(model.IsGallery);
        Assert.Equal("driver", model.Search);
        model.OpenChampionshipCommand.Execute(card);
        var view=new ChampionshipView(model);
        Assert.Same(model,view.DataContext);
        var tabs=view.GetLogicalDescendants().OfType<TabControl>().Single();
        Assert.Equal(4,tabs.Items.Count);
        var window=new Window { Content=view,Width=1100,Height=720 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var filters = view.GetLogicalDescendants().OfType<WrapPanel>()
                .Single(panel => panel.GetLogicalDescendants().OfType<TextBox>().Count() == 2);
            var fields = filters.Children.OfType<StackPanel>().ToArray();
            void LayoutFilters(int width)
            {
                filters.Measure(new global::Avalonia.Size(width, double.PositiveInfinity));
                filters.Arrange(new global::Avalonia.Rect(0, 0, width, filters.DesiredSize.Height));
            }
            LayoutFilters(990);
            Assert.Equal(5, fields.Length);
            Assert.All(fields, field => Assert.Equal(fields[0].Bounds.Y, field.Bounds.Y));
            Assert.True(fields[3].Bounds.X >= fields[2].Bounds.Right);
            LayoutFilters(530);
            Assert.True(fields[^1].Bounds.Y > fields[0].Bounds.Y);
            foreach(var item in tabs.Items.Cast<TabItem>())
            {
                tabs.SelectedItem=item; window.UpdateLayout();
                foreach(var grid in view.GetLogicalDescendants().OfType<DataGrid>())
                {
                    Assert.True(grid.IsReadOnly);
                    Assert.False(grid.CanUserSortColumns);
                }
            }
        }
        finally { window.Close(); }
    }
}
