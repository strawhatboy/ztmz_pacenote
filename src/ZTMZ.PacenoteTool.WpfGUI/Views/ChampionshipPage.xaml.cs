using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Core.Championships;

namespace ZTMZ.PacenoteTool.WpfGUI.Views;

public partial class ChampionshipPage : Page
{
    private readonly ChampionshipViewModel _model;
    private readonly INavigationService _navigation;

    public ChampionshipPage(ChampionshipViewModel model, INavigationService navigation)
    {
        InitializeComponent();
        DataContext = _model = model;
        _navigation = navigation;
        Loaded += async (_, _) => await _model.EnsureLoadedAsync();
        Unloaded += (_, _) => { if (!_model.IsDetail) _model.Dispose(); };
    }

    private void OnCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ChampionshipCard card })
        {
            _model.OpenChampionshipCommand.Execute(card);
            _navigation.NavigateWithHierarchy(typeof(ChampionshipDetailPage));
        }
    }
}

public sealed class ChampionshipCardImageConverter : System.Windows.Data.IValueConverter
{
 public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) {
  if (value is not byte[] bytes) return null;
  try { using var stream = new MemoryStream(bytes); var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit(); image.Freeze(); return image; }
  catch (Exception) { return null; }
 }
 public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}
