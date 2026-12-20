using Wpf.Ui.Controls;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;

namespace ZTMZ.PacenoteTool.WpfGUI.Views;

public partial class VoicePackagePage : INavigableView<VoicePackagePageVM>
{
    private async void OnCopy(object sender, System.Windows.RoutedEventArgs args) => await StartProject(false);
    private async void OnMove(object sender, System.Windows.RoutedEventArgs args) => await StartProject(true);

    private async System.Threading.Tasks.Task StartProject(bool move)
    {
        if (!ViewModel.CanCreateProject) return;
        try
        {
            var projects = App.GetService<VoicePage>().Projects;
            if (move) await projects.ConvertAsync(ViewModel.VoicePackagePath);
            else await projects.CreateAsync(ViewModel.VoicePackagePath);
        }
        catch (System.Exception error) { await StudioUI.Prompt(this, error.Message, false); }
    }

    public VoicePackagePageVM ViewModel { get; }

    public VoicePackagePage(VoicePackagePageVM viewModel)
    {
        ViewModel = viewModel;
        DataContext = this;

        InitializeComponent();
    }
}

