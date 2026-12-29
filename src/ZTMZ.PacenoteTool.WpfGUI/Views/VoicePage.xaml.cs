using Wpf.Ui.Controls;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;

namespace ZTMZ.PacenoteTool.WpfGUI.Views;

public partial class VoicePage : INavigableView<VoicePageVM>
{
    public VoicePageVM ViewModel { get; }

    public VoicePage(VoicePageVM viewModel)
    {
        ViewModel = viewModel;
        DataContext = this;

        InitializeComponent();
        Projects = new VoiceProjectList(this, VoiceProjectsPanel, OpenEditor);
        StudioUI.BindAction(NewVoicePackage, () => Projects.CreateAsync(null));
        StudioUI.BindAction(VoiceUsageLink, () => StudioUI.ShowUsageNoticeAsync(this));
        Loaded += (_, _) => Projects.Refresh();
    }

    internal VoiceProjectList Projects { get; }

    private void OpenEditor(VoiceProject project)
    {
        App.GetService<VoiceEditorPage>().Open(project, ViewModel);
        App.GetService<INavigationService>().NavigateWithHierarchy(typeof(VoiceEditorPage));
    }
}

