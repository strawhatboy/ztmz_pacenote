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
        try
        {
            var directories = _projects.Directories().Order().ToArray();
            if (directories.Length == 0) return;
            panel.Children.Add(new TextBlock { Text = T("mine"), FontWeight = FontWeights.SemiBold,
                FontSize = 20, Margin = new Thickness(0, 16, 0, 10) });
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

public partial class VoiceProjectCard : UserControl
{
    public VoiceProjectCard() => InitializeComponent();

    internal void ShowProject(CoDriverPackageInfo info)
    {
        ProjectTitle.Text = info.name;
        Details.Text = string.Join("  ·  ", new[] { info.language, "v" + info.version, info.author }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        SetCoverage(SimpleBar, SimplePercent, info.integrity_simple);
        SetCoverage(NormalBar, NormalPercent, info.integrity_normal);
        SetCoverage(ComplexBar, ComplexPercent, info.integrity_complex);
#if AVALONIA_UI
        ToolTip.SetTip(ProjectTitle, info.name);
        ToolTip.SetTip(Details, Details.Text);
#else
        ProjectTitle.ToolTip = info.name;
        Details.ToolTip = Details.Text;
#endif
    }

    private static void SetCoverage(ProgressBar bar, TextBlock percent, float value)
    {
        bar.Value = Math.Clamp(value, 0, 1);
        percent.Text = bar.Value.ToString("P0");
    }
}
