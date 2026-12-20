#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;
#if AVALONIA_UI
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using FluentAvalonia.UI.Controls;
using ZTMZ.PacenoteTool.Avalonia.Services;
using static ZTMZ.PacenoteTool.Avalonia.Views.StudioUI;
namespace ZTMZ.PacenoteTool.Avalonia.Views;
#else
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static ZTMZ.PacenoteTool.WpfGUI.Views.StudioUI;
namespace ZTMZ.PacenoteTool.WpfGUI.Views;
#endif

public partial class VoiceEditor : UserControl
{
    private VoiceProject _project = null!;
    private Action<string> _preview = null!;
    private Action _close = null!;
    private bool _busy;
    internal bool CanLeave => !_busy;
    private VoiceCue? Selected => CueList.SelectedItem as VoiceCue;

    public VoiceEditor()
    {
        InitializeComponent();
        Level.ItemsSource = new[] { T("all"), LevelName("simple"), LevelName("normal"), LevelName("complex") };
        Level.SelectedIndex = 0;
        Query.TextChanged += (_, _) => Filter();
        Level.SelectionChanged += (_, _) => Filter();
        Missing.Click += (_, _) => Filter();
        CueList.SelectionChanged += (_, _) => ShowTakes();
#if AVALONIA_UI
        Query.PlaceholderText = T("search");
        DragDrop.SetAllowDrop(CueList, true);
        DragDrop.SetAllowDrop(AudioPanel, true);
        foreach (var target in new Control[] { CueList, AudioPanel })
        {
            target.AddHandler(DragDrop.DragOverEvent, OnDrag, RoutingStrategies.Bubble, handledEventsToo: true);
            target.AddHandler(DragDrop.DragLeaveEvent, OnLeave, RoutingStrategies.Bubble, handledEventsToo: true);
            target.AddHandler(DragDrop.DropEvent, OnDrop, RoutingStrategies.Bubble, handledEventsToo: true);
        }
#else
        Query.ToolTip = T("search");
        CueList.AllowDrop = true;
        AudioPanel.AllowDrop = true;
        foreach (var target in new UIElement[] { CueList, AudioPanel })
        {
            target.PreviewDragOver += OnDrag;
            target.PreviewDragLeave += OnLeave;
            target.PreviewDrop += OnDrop;
        }
#endif
    }

    internal void Start(VoiceProject project, Action<string> preview, Action close)
    {
        _project = project;
        _preview = preview;
        _close = close;
        UpdateView();
    }

    private static string LevelName(string key) => I18NLoader.Instance["integrityLevel." + key];

    private void UpdateView()
    {
        var info = _project.Info;
        Heading.Text = $"{info.name}   {info.version}";
        Coverage.Text = $"{LevelName("simple")} {info.integrity_simple:P0}     {LevelName("normal")} {info.integrity_normal:P0}     {LevelName("complex")} {info.integrity_complex:P0}";
        Filter();
    }

    private void Filter()
    {
        if (_project == null) return;
        var old = Selected;
        var query = Query.Text?.Trim() ?? "";
        var items = _project.Cues.Where(c => c.Matches(query, Level.SelectedIndex, Missing.IsChecked == true)).ToArray();
        CueList.ItemsSource = items;
        CueList.SelectedItem = items.FirstOrDefault(c => c == old) ?? items.FirstOrDefault();
        if (Selected != null) CueList.ScrollIntoView(Selected);
        ShowTakes();
    }

    private void ShowTakes()
    {
        var cue = Selected;
        CueTitle.Text = cue?.Label ?? "";
        Token.Text = cue?.Token ?? "";
        AddFiles.IsEnabled = cue != null;
        Takes.Children.Clear();
#if AVALONIA_UI
        EmptyHint.IsVisible = cue?.Takes.Count == 0;
#else
        EmptyHint.Visibility = cue?.Takes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
#endif
        if (cue == null) return;
        foreach (var take in cue.Takes)
        {
            Takes.Children.Add(new TextBlock { Text = take.Name, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) });
            var buttons = new WrapPanel();
            buttons.Children.Add(ActionButton(I18NLoader.Instance["voicePackageDetails.listen"], () =>
            {
                _preview(take.Path);
                return Task.CompletedTask;
            }));
            buttons.Children.Add(ActionButton(T("replace"), () => Run(async () =>
            {
                var files = await Pick(this, false);
                if (files.Length == 1 && await Prompt(this, string.Format(T("replaceAsk"), take.Name)))
                    await Task.Run(() => _project.Add([(cue, files[0])], take));
            })));
            buttons.Children.Add(ActionButton(T("remove"), () => Run(async () =>
            {
                if (await Prompt(this, string.Format(T("removeAsk"), take.Name)))
                    await Task.Run(() => _project.Remove(take));
            })));
            Takes.Children.Add(buttons);
        }
    }

    private async Task Run(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        Body.IsEnabled = false;
        StatusLine.Text = "";
        try { await action(); }
        catch (Exception ex) { StatusLine.Text = ex.Message; }
        finally
        {
            _busy = false;
            Body.IsEnabled = true;
            UpdateView();
        }
    }

    private void OnDone(object? sender, RoutedEventArgs e) => _close();
    private async void OnInfo(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        var info = await VoiceForm.ShowForm(this, _project.Info);
        if (info != null) _project.Save(info);
    });
    private async void OnAdd(object? sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (Selected is not { } cue) return;
        var files = await Pick(this, true);
        if (files.Length > 0) await Add(cue, files);
    });

    private async Task Add(VoiceCue cue, string[] files)
    {
        await Task.Run(() => _project.Add(files.Select(path => (cue, path))));
        StatusLine.Text = string.Format(T("added"), files.Length);
    }

    private async void OnBatch(object? sender, RoutedEventArgs e) => await Run(async () =>
        await Batch(await Pick(this, true)));

    private async Task Batch(string[] files)
    {
        if (files.Length == 0) return;
        var (matches, skipped) = _project.Match(files);
        var report = string.Format(T("matched"), matches.Count, skipped.Count);
        if (skipped.Count > 0) report += Environment.NewLine + string.Join(Environment.NewLine, skipped.Take(12))
            + (skipped.Count > 12 ? "…" : "");
        if (!await Prompt(this, report, matches.Count > 0) || matches.Count == 0) return;
        await Task.Run(() => _project.Add(matches));
        StatusLine.Text = string.Format(T("added"), matches.Count);
    }

    private async void OnRefresh(object? sender, RoutedEventArgs e) => await Run(() => Task.Run(_project.Sync));
    private async void OnExport(object? sender, RoutedEventArgs e) => await Run(() => ExportProject(this, _project));
    private async void OnFolder(object? sender, RoutedEventArgs e) => await Run(() =>
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_project.Info.Path) { UseShellExecute = true });
        return Task.CompletedTask;
    });

#if AVALONIA_UI
    private static VoiceCue? Row(DragEventArgs e) => (e.Source as Control)?.DataContext as VoiceCue;
    private static bool HasFiles(DragEventArgs e) => e.DataTransfer.Contains(DataFormat.File);
    private static string[] Files(DragEventArgs e) => e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray() ?? [];
#else
    private static VoiceCue? Row(DragEventArgs e) => (e.OriginalSource as FrameworkElement)?.DataContext as VoiceCue;
    private static bool HasFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);
    private static string[] Files(DragEventArgs e) => e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];
#endif

    // Moving across the list on the way to the details pane must not retarget the drop.
    private VoiceCue? DropTarget(object? sender, DragEventArgs e) => sender == AudioPanel ? Selected : Row(e);

    private Border? _highlightedRow;
    private static readonly SolidColorBrush DropBrush = new(Color.FromArgb(255, 54, 136, 207));

    private void HighlightRow(Border? row)
    {
        if (_highlightedRow == row) return;
        if (_highlightedRow != null) _highlightedRow.BorderBrush = Brushes.Transparent;
        _highlightedRow = row;
        if (row != null) row.BorderBrush = DropBrush;
    }

    private static Border? RowSurface(DragEventArgs e)
    {
#if AVALONIA_UI
        for (var node = e.Source as Visual; node != null; node = node.GetVisualParent())
#else
        for (var node = e.OriginalSource as Visual; node != null; node = VisualTreeHelper.GetParent(node) as Visual)
#endif
        {
            if (node is Border { Name: "CueSurface" } surface) return surface;
            if (node is ListBoxItem) break;
        }
        return null;
    }

    private void OnDrag(object? sender, DragEventArgs e)
    {
        var accept = !_busy && HasFiles(e) && (sender != AudioPanel || Selected != null);
        HighlightRow(accept && sender == CueList ? RowSurface(e) : null);
        DropHighlight.Opacity = accept && sender == AudioPanel ? 1 : 0;
#if AVALONIA_UI
        e.DragEffects = accept ? DragDropEffects.Copy : DragDropEffects.None;
#else
        e.Effects = accept ? DragDropEffects.Copy : DragDropEffects.None;
#endif
        e.Handled = true;
    }

    private void OnLeave(object? sender, DragEventArgs e)
    {
        HighlightRow(null);
        DropHighlight.Opacity = 0;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        OnLeave(sender, e);
        var cue = DropTarget(sender, e);
        if (_busy || !HasFiles(e) || (sender == AudioPanel && cue == null)) return;
#if AVALONIA_UI
        e.DragEffects = DragDropEffects.Copy;
#else
        e.Effects = DragDropEffects.Copy;
#endif
        await Run(async () =>
        {
            var files = Files(e);
            if (files.Length == 0) return;
            if (files.Any(Directory.Exists))
            {
                await Batch(files.SelectMany(path => Directory.Exists(path) ? Directory.GetFiles(path) : new[] { path }).ToArray());
            }
            else if (cue != null)
            {
                CueList.SelectedItem = cue;
                await Add(cue, files);
            }
            else await Batch(files);
        });
    }
}
