#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base;
#if AVALONIA_UI
using Avalonia;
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
        try
        {
            var directories = _projects.Directories().Order().ToArray();
            if (directories.Length == 0) return;
            var heading = new TextBlock { Text = T("mine"), VerticalAlignment = VerticalAlignment.Center };
#if AVALONIA_UI
            heading.Classes.Add("section-heading");
#else
            heading.SetResourceReference(FrameworkElement.StyleProperty, "VoiceSectionHeading");
#endif
            panel.Children.Add(new Border { Child = heading, MinHeight = 32, Margin = new Thickness(0, 12, 0, 8) });
            foreach (var dir in directories)
            {
                try
                {
                    var info = VoiceProjects.Read(dir);
                    var row = new VoiceProjectCard();
                    row.ShowProject(info);
                    BindAction(row.EditProject, () => { open(_projects.Open(dir)); return Task.CompletedTask; });
                    BindAction(row.ExportPackage, () => ExportProject(owner, _projects.Open(dir)));
                    panel.Children.Add(row);
                }
                catch (Exception ex) { panel.Children.Add(new TextBlock { Text = ex.Message }); }
            }
        }
        catch (Exception ex) { panel.Children.Add(new TextBlock { Text = ex.Message }); }
    }

    public async Task CreateAsync(string? source)
    {
        if (source != null && !await ShowUsageNoticeAsync(owner, VoiceUsageAction.Copy)) return;
        var info = await VoiceForm.ShowForm(owner, source == null ? null : VoiceProjects.Read(source), source != null);
        if (info == null) return;
        var project = await Task.Run(() => _projects.Create(info, source));
        Refresh();
        open(project);
    }

    public async Task ConvertAsync(string source)
    {
        if (!await ShowUsageNoticeAsync(owner, VoiceUsageAction.Move)) return;
        var project = _projects.ConvertInstalled(source);
        Refresh();
        open(project);
    }
}

public partial class VoiceProjectCard : UserControl
{
    public VoiceProjectCard() => InitializeComponent();

    internal void ShowProject(CoDriverPackageInfo info)
    {
        var description = string.Join("  ·  ", new[] { info.author, info.description }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
#if AVALONIA_UI
        Summary.DataContext = new ViewModels.VoicePackageChoice(new VoicePackageSnapshot(
            info.id, info.name, description, info.gender, info.language, info.homepage,
            info.version, info.version, info.Path, "", false, false, false,
            info.integrity_simple, info.integrity_normal, info.integrity_complex));
#else
        Summary.DataContext = new Models.CodriverPackageUpdateFile(info)
        {
            Version = info.version,
            Description = description
        };
#endif
    }
}

public partial class VoiceCardSummary : UserControl
{
    public VoiceCardSummary() => InitializeComponent();
}
