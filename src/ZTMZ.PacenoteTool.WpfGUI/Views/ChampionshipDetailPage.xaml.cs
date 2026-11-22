using System.ComponentModel;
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
        Loaded += (_, _) =>
        {
            UpdateRoundColumns(model);
            model.PropertyChanged += OnModelChanged;
        };
        Unloaded += (_, _) =>
        {
            model.PropertyChanged -= OnModelChanged;
            model.BackCommand.Execute(null);
        };
    }

    private void OnModelChanged(object sender, PropertyChangedEventArgs change)
    {
        if (change.PropertyName == nameof(ChampionshipViewModel.RoundHeaders))
            UpdateRoundColumns((ChampionshipViewModel)sender);
    }

    private int _roundColumnCount;

    private void UpdateRoundColumns(ChampionshipViewModel model)
    {
        // The notes column stays at the end of the standings.
        var columns = StandingsGrid.Columns;
        while (_roundColumnCount > 0)
        {
            columns.RemoveAt(columns.Count - 2);
            _roundColumnCount--;
        }
        foreach (var header in model.RoundHeaders)
        {
            columns.Insert(columns.Count - 1, new DataGridTextColumn
            {
                Header = header,
                Binding = new System.Windows.Data.Binding($"RoundPoints[{_roundColumnCount}]"),
                Width = DataGridLength.Auto
            });
            _roundColumnCount++;
        }
    }

    private void OnReferenceClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && DataContext is ChampionshipViewModel model)
            model.OpenReferenceCommand.Execute(button.DataContext);
    }
}
