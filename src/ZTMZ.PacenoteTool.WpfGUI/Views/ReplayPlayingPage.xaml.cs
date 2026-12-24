using System.Windows.Controls.Primitives;
using Wpf.Ui.Controls;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;

namespace ZTMZ.PacenoteTool.WpfGUI.Views;

public partial class ReplayPlayingPage : INavigableView<ReplayPlayingPageVM>
{
    private NLog.Logger _logger = NLog.LogManager.GetCurrentClassLogger();
    public ReplayPlayingPageVM ViewModel { get; }

    public ReplayPlayingPage(ReplayPlayingPageVM viewModel)
    {
        ViewModel = viewModel;
        DataContext = this;

        InitializeComponent();
        ViewModel.Player = videoPlayer;
        videoPlayer.MediaOpened += (_, _) => ViewModel.MediaOpened();
        videoPlayer.MediaEnded += (_, _) => ViewModel.MediaEnded();
        videoPlayer.MediaFailed += (_, e) =>
        {
            if (!ViewModel.HasVideo) return;
            _logger.Warn(e.ErrorException, "Replay video unavailable. Continuing with telemetry.");
            ViewModel.MediaFailed();
        };
    }

    private void thumb_DragStarted(object sender, DragStartedEventArgs e) => ViewModel.BeginDrag();
    private void thumb_DragCompleted(object sender, DragCompletedEventArgs e) => ViewModel.EndDrag(sl_video.Value);
}
