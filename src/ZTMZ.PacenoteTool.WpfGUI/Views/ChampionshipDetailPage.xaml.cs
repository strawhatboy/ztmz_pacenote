using System.Windows;
using System.Windows.Controls;
using ZTMZ.PacenoteTool.Core.Championships;

namespace ZTMZ.PacenoteTool.WpfGUI.Views;

public partial class ChampionshipDetailPage : Page
{
    public ChampionshipDetailPage(ChampionshipViewModel model)
    {
        DataContext = model;
        InitializeComponent();
        Unloaded += (_, _) => model.BackCommand.Execute(null);
    }

    private void OnReferenceClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && DataContext is ChampionshipViewModel model)
            model.OpenReferenceCommand.Execute(button.DataContext);
    }
}
