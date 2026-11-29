using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using ZTMZ.PacenoteTool.Avalonia.Services;
using ZTMZ.PacenoteTool.Core.Championships;

namespace ZTMZ.PacenoteTool.Avalonia.Views;

public sealed partial class ChampionshipView : UserControl
{
    private readonly ChampionshipViewModel _model;
    internal ChampionshipViewModel Model => _model;
    private Bitmap? _bitmap;
    public ChampionshipView() : this(null) { }
    internal ChampionshipView(ChampionshipViewModel? model)
    {
        InitializeComponent();
        _model = model ?? new ChampionshipViewModel(AvaloniaLocalization.Get, uri => Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }));
        DataContext = _model;
        UpdateRoundColumns(_model);
        _model.PropertyChanged += OnModelChanged;
        DetachedFromVisualTree += (_, _) => { _model.Dispose(); };
    }
    public System.Threading.Tasks.Task EnsureLoadedAsync() => _model.EnsureLoadedAsync();
    private void OnCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button) _model.OpenChampionshipCommand.Execute(button.DataContext);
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
            var roundIndex = _roundColumnCount;
            columns.Insert(columns.Count - 1, new DataGridTemplateColumn
            {
                Header = header,
                CellTemplate = new FuncDataTemplate<ChampionshipTableRow>((row, _) => new TextBlock
                {
                    Text = row?.RoundPoints.ElementAtOrDefault(roundIndex),
                    Margin = new Thickness(8, 0),
                    VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center
                }),
                Width = DataGridLength.Auto
            });
            _roundColumnCount++;
        }
    }

    private void OnReferenceClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button button) _model.OpenReferenceCommand.Execute(button.DataContext);
    }
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChampionshipViewModel.RoundHeaders)) UpdateRoundColumns(_model);
        if (e.PropertyName != nameof(ChampionshipViewModel.CoverBytes)) return;
        var image = this.FindControl<Image>("CoverImage")!;
        image.Source = null; _bitmap?.Dispose(); _bitmap = null;
        if (_model.CoverBytes == null) return;
        try
        {
            using var stream = new MemoryStream(_model.CoverBytes);
            _bitmap = new Bitmap(stream);
            image.Source = _bitmap;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException) { }
    }
}

public sealed class ChampionshipCardImageConverter : global::Avalonia.Data.Converters.IValueConverter
{
 private readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], Bitmap> _images = new();
 public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) {
  if (value is not byte[] bytes) return null;
  try { return _images.GetValue(bytes, data => { using var stream = new MemoryStream(data); return new Bitmap(stream); }); }
  catch (Exception) { return null; }
 }
 public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}
