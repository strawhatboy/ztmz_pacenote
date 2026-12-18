#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;
#if AVALONIA_UI
using Avalonia;
using FontWeights = Avalonia.Media.FontWeight;
using StudioOwner = Avalonia.Controls.Control;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using FluentAvalonia.UI.Controls;
using ZTMZ.PacenoteTool.Avalonia.Services;
using static ZTMZ.PacenoteTool.Avalonia.Views.StudioUI;
namespace ZTMZ.PacenoteTool.Avalonia.Views;
#else
using System.Windows;
using StudioOwner = System.Windows.FrameworkElement;
using System.Windows.Controls;
using System.Windows.Media;
using static ZTMZ.PacenoteTool.WpfGUI.Views.StudioUI;
namespace ZTMZ.PacenoteTool.WpfGUI.Views;
#endif

internal sealed class VoiceProjectList(StudioOwner owner, StackPanel panel, Action<VoiceProject> open)
{
    private readonly VoiceProjects _projects = new(AppLevelVariables.Instance);

    public void Refresh()
    {
        panel.Children.Clear();
        var create = ActionButton("+  " + T("new"), () => CreateAsync(null));
        create.HorizontalAlignment = HorizontalAlignment.Stretch;
        create.HorizontalContentAlignment = HorizontalAlignment.Left;
        create.Padding = new Thickness(16, 10, 16, 10);
        panel.Children.Add(create);
        try
        {
            var directories = _projects.Directories().Order().ToArray();
            if (directories.Length == 0) return;
            panel.Children.Add(new TextBlock { Text = T("mine"), FontWeight = FontWeights.SemiBold,
                FontSize = 18, Margin = new Thickness(0, 12, 0, 8) });
            foreach (var dir in directories)
            {
                try
                {
                    var info = VoiceProjects.Read(dir);
                    var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                    var export = ActionButton(I18NLoader.Instance["misc.export"], () => ExportProject(owner, _projects.Open(dir)));
                    var edit = ActionButton(T("edit"), () => { open(_projects.Open(dir)); return Task.CompletedTask; });
                    DockPanel.SetDock(export, Dock.Right);
                    DockPanel.SetDock(edit, Dock.Right);
                    row.Children.Add(export);
                    row.Children.Add(edit);
                    row.Children.Add(new TextBlock { Text = $"{info.name}    {info.language}    {info.version}    {info.author}",
                        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                    panel.Children.Add(row);
                }
                catch (Exception ex) { panel.Children.Add(new TextBlock { Text = ex.Message }); }
            }
        }
        catch (Exception ex) { panel.Children.Add(new TextBlock { Text = ex.Message }); }
    }

    public async Task CreateAsync(string? source)
    {
        var info = await VoiceForm.ShowForm(owner, source == null ? null : VoiceProjects.Read(source), source != null);
        if (info == null) return;
        var project = await Task.Run(() => _projects.Create(info, source));
        Refresh();
        open(project);
    }

    public async Task ConvertAsync(string source)
    {
        if (!await Prompt(owner, T("moveAsk"))) return;
        var project = _projects.ConvertInstalled(source);
        Refresh();
        open(project);
    }
}
