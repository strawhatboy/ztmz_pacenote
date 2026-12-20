using System;
using System.Net.Http;
using System.Threading;
using System.Windows;
using Wpf.Ui.Controls;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.WpfGUI.Views.Dialog
{
    /// <summary>
    /// Interaction logic for NewUpdateDialog.xaml
    /// </summary>
    public partial class NewUpdateDialog : ContentDialog
    {
        private readonly string _newVersion;
        private readonly Uri _notesUri;
        private CancellationTokenSource? _notesRequest;
        private readonly ContentDialogHost _dialogHost;
        public NewUpdateDialog(ContentDialogHost dialogHost, string newVersion, string currentVersion, string changelogUrl) : base(dialogHost)
        {
            _dialogHost = dialogHost;
            _newVersion = newVersion;
            InitializeComponent();
            this.tb_content.Text = string.Format(I18NLoader.Instance["dialog.newUpdate.content"],
                newVersion, currentVersion);
            _notesUri = new Uri(changelogUrl, UriKind.Absolute);
            if (RepositoryHttpReader.IsOfficialRawFile(_notesUri))
            {
                wb_Changelog.Visibility = Visibility.Collapsed;
                ReleaseNotes.Visibility = Visibility.Visible;
            }
            else
                wb_Changelog.Navigate(_notesUri);
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            _dialogHost.SizeChanged += OnHostSizeChanged;
            UpdateDialogSize();
            if (ReleaseNotes.Visibility != Visibility.Visible) return;

            using var request = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            _notesRequest = request;
            try
            {
                var text = await RepositoryHttpReader.GetAsync(App.GetService<HttpClient>(), _notesUri.AbsoluteUri,
                    (content, token) => content.ReadAsStringAsync(token), request.Token);
                if (!request.IsCancellationRequested) ReleaseNotes.Text = text;
            }
            catch (Exception ex)
            {
                if (_notesRequest != request) return;
                NLog.LogManager.GetCurrentClassLogger().Warn(ex, "Could not load release notes.");
                ReleaseNotes.Text = _notesUri.ToString();
            }
            finally
            {
                if (_notesRequest == request) _notesRequest = null;
            }
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _dialogHost.SizeChanged -= OnHostSizeChanged;
            var request = _notesRequest;
            _notesRequest = null;
            request?.Cancel();
        }

        private void OnHostSizeChanged(object sender, SizeChangedEventArgs e) => UpdateDialogSize();

        private void UpdateDialogSize()
        {
            if (_dialogHost.ActualWidth > 0 && _dialogHost.ActualHeight > 0)
            {
                DialogWidth = Math.Min(960, Math.Max(0, _dialogHost.ActualWidth - 48));
                DialogHeight = Math.Min(680, Math.Max(0, _dialogHost.ActualHeight - 48));
                // ContentDialog measures its body inside a ScrollViewer, so a
                // star row alone leaves WebBrowser at its 150-DIP default height.
                // Reserve space for the title, action buttons and template padding.
                ChangelogLayout.Height = Math.Max(0, DialogHeight - 200);
            }
        }

        private void chkbox_skip_Click(object sender, RoutedEventArgs e) 
        {
            if (this.chkbox_skip != null)
            {
                if (this.chkbox_skip.IsChecked.HasValue && this.chkbox_skip.IsChecked.Value)
                {
                    Config.Instance.SkippedVersion = _newVersion;
                    Config.Instance.SaveUserConfig();
                }
            }
        }
    }
}
