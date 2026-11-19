using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Xunit;
using ZTMZ.PacenoteTool.Avalonia.Views;
using ZTMZ.PacenoteTool.Core.Championships;

namespace ZTMZ.PacenoteTool.Avalonia.Tests;

public sealed class ChampionshipViewTest
{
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
