// To record video with OBS

using System;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using OBSWebsocketDotNet;
using OBSWebsocketDotNet.Types;
using OBSWebsocketDotNet.Types.Events;

namespace ZTMZ.PacenoteTool.Base;

public enum ObsConnectionState
{
    Disabled,
    Disconnected,
    Connecting,
    Connected,
    Failed
}

public sealed record ObsConnectionStatus(ObsConnectionState State, string ErrorMessage)
{
    public bool IsConnected => State == ObsConnectionState.Connected;
}

public class ObsManager : IDisposable {
    private readonly NLog.Logger _logger = NLog.LogManager.GetCurrentClassLogger();
    private static ObsManager _instance;
    private static readonly object _lock = new object();
    private readonly SemaphoreSlim _connectGate = new(1, 1);
    private readonly object _connectionStateLock = new();
    private int _connectionRevision;

    private readonly ObsRecordingSession _recording = new();
    private OBSWebsocket _obs;
    private string _connectedUrl;
    private string _connectedPassword;

    private bool MatchesSettings() =>
        _connectedUrl == Config.Instance.ReplayOBSWebsocketUrl &&
        _connectedPassword == Config.Instance.ReplayOBSWebsocketPassword;

    private ObsConnectionStatus _connectionStatus = new(ObsConnectionState.Disabled, string.Empty);

    private ObsManager() { }

    public event Action RecordStarted;
    public event Action RecordStopped;
    public event Action<ObsConnectionStatus> ConnectionStatusChanged;

    public ObsConnectionStatus ConnectionStatus
    {
        get
        {
            lock (_connectionStateLock)
            {
                return _connectionStatus;
            }
        }
    }

    public static ObsManager Instance {
        get {
            lock (_lock) {
                if (_instance == null) {
                    _instance = new ObsManager();
                }
                return _instance;
            }
        }
    }

    public void RefreshConnectionStatus()
    {
        // An old probe or handshake must not overwrite the status for edited settings.
        Interlocked.Increment(ref _connectionRevision);
        if (!Config.Instance.ReplayOBSSave)
        {
            SetConnectionStatus(ObsConnectionState.Disabled);
            return;
        }

        if (_obs?.IsConnected == true && MatchesSettings())
        {
            SetConnectionStatus(ObsConnectionState.Connected);
            return;
        }

        SetConnectionStatus(ObsConnectionState.Disconnected);
    }

    public async Task<bool> Connect() {
        var revision = Volatile.Read(ref _connectionRevision);
        bool Superseded() => revision != Volatile.Read(ref _connectionRevision);
        if (!Config.Instance.ReplayOBSSave) {
            _logger.Info("OBS recording is disabled wont connect to OBS");
            SetConnectionStatus(ObsConnectionState.Disabled, revision: revision);
            return false;
        }

        await _connectGate.WaitAsync().ConfigureAwait(false);
        OBSWebsocket connection = null;
        try {
            if (Superseded()) return false;
            if (!Config.Instance.ReplayOBSSave)
            {
                SetConnectionStatus(ObsConnectionState.Disabled, revision: revision);
                return false;
            }

            if (_obs?.IsConnected == true && MatchesSettings()) {
                SetConnectionStatus(ObsConnectionState.Connected, revision: revision);
                return true;
            }

            // Keep the recording connection alive until its stage finishes.
            if (_recording.IsRecording)
            {
                SetConnectionStatus(ObsConnectionState.Disconnected, revision: revision);
                return false;
            }

            var url = Config.Instance.ReplayOBSWebsocketUrl;
            var password = Config.Instance.ReplayOBSWebsocketPassword;
            _logger.Info("Connecting to OBS");
            SetConnectionStatus(ObsConnectionState.Connecting, revision: revision);

            var timeout = Math.Max(1, Config.Instance.ReplayOBSWebsocketTimeout);
            var endpointFailure = await ProbeWebSocketEndpointAsync(url, timeout).ConfigureAwait(false);
            if (Superseded()) return false;
            if (endpointFailure != null)
            {
                _logger.Error("Failed to connect to OBS: {0}", endpointFailure);
                SetConnectionStatus(ObsConnectionState.Failed, endpointFailure, revision: revision);
                return false;
            }

            var previousConnection = _obs;
            var connected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            connection = new OBSWebsocket();
            connection.Connected += (_, _) => {
                if (!ReferenceEquals(_obs, connection))
                {
                    return;
                }

                _logger.Info("OBS connected!");
                connected.TrySetResult(true);
            };
            connection.Disconnected += (_, _) => {
                if (!ReferenceEquals(_obs, connection))
                {
                    return;
                }

                _recording.Release();
                SetConnectionStatus(
                    Config.Instance.ReplayOBSSave
                        ? ObsConnectionState.Disconnected
                        : ObsConnectionState.Disabled);
            };
            connection.RecordStateChanged += (_, args) =>
            {
                if (ReferenceEquals(_obs, connection)) RecordStateChanged(connection, args);
            };
            _obs = connection;
            _connectedUrl = url;
            _connectedPassword = password;
            DisconnectQuietly(previousConnection);

            connection.ConnectAsync(url, password);
            var didConnect = await Task.WhenAny(connected.Task, Task.Delay(timeout)).ConfigureAwait(false) == connected.Task;
            if (Superseded())
            {
                if (ReferenceEquals(_obs, connection)) _obs = null;
                DisconnectQuietly(connection);
                return false;
            }
            if (!didConnect) {
                if (ReferenceEquals(_obs, connection))
                {
                    _obs = null;
                }

                DisconnectQuietly(connection);
                var message = $"Connection timed out after {timeout} ms.";
                _logger.Error("Failed to connect to OBS because of timeout");
                SetConnectionStatus(ObsConnectionState.Failed, message, revision: revision);
                return false;
            }

            if (!connection.IsConnected || !ReferenceEquals(_obs, connection) ||
                !Config.Instance.ReplayOBSSave || !MatchesSettings())
            {
                if (ReferenceEquals(_obs, connection))
                {
                    _obs = null;
                }

                DisconnectQuietly(connection);
                SetConnectionStatus(Config.Instance.ReplayOBSSave
                    ? ObsConnectionState.Disconnected : ObsConnectionState.Disabled, revision: revision);
                return false;
            }

            SetConnectionStatus(ObsConnectionState.Connected, revision: revision);
            return true;
        } catch (Exception ex) {
            if (ReferenceEquals(_obs, connection))
            {
                _obs = null;
            }

            DisconnectQuietly(connection);
            var message = GetConnectionErrorMessage(ex);
            _logger.Error(ex, "Failed to connect to OBS");
            SetConnectionStatus(ObsConnectionState.Failed, message, revision: revision);
            return false;
        }
        finally
        {
            _connectGate.Release();
        }
    }

    private void RecordStateChanged(object sender, RecordStateChangedEventArgs e) {
        _logger.Info($"OBS record state changed to {e.OutputState}");
        if (e.OutputState.State == OutputState.OBS_WEBSOCKET_OUTPUT_STARTED) {
            RecordStarted?.Invoke();
        } else if (e.OutputState.State == OutputState.OBS_WEBSOCKET_OUTPUT_STOPPED) {
            _recording.Release();
            RecordStopped?.Invoke();
        }
    }

    public async void StartRecording() {
        if (!Config.Instance.ReplayOBSSave) {
            _logger.Info("OBS recording is disabled wont start recording video with OBS");
            return;
        }

        var request = _recording.Begin();
        try
        {
            if (!await Connect()) return;
            var connection = _obs;
            if (connection?.IsConnected != true || !Config.Instance.ReplayOBSSave || !MatchesSettings()) return;

            _recording.TryStart(request, () => connection.GetRecordStatus().IsRecording,
                connection.StartRecord, connection.StopRecord);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Could not start OBS recording.");
        }
    }

    public string AbnormallyStopRecording() {
        var video_path = StopRecording();
        if (!string.IsNullOrEmpty(video_path) && Config.Instance.ReplayCleanUpAbnormalVideo) {
            try {
                System.IO.File.Delete(video_path);
                _logger.Info($"Deleted video at {video_path} because of abnormal stop");
            } catch (Exception ex) {
                _logger.Error($"Failed to delete video at {video_path} because of \n{ex.ToString()}");
            }
        }
        return video_path;
    }

    public string StopRecording()
    {
        // The user may have turned the switch off since we started the recording.
        try { return _recording.Stop(); }
        catch (Exception ex)
        {
            _logger.Error(ex, "Could not stop OBS recording.");
            return string.Empty;
        }
    }

    public void Dispose()
    {
        Interlocked.Increment(ref _connectionRevision);
        StopRecording();
        var connection = _obs;
        _obs = null;
        DisconnectQuietly(connection);
        SetConnectionStatus(ObsConnectionState.Disabled);
    }

    private void SetConnectionStatus(ObsConnectionState state, string errorMessage = "", int? revision = null)
    {
        var status = new ObsConnectionStatus(state, errorMessage);
        lock (_connectionStateLock)
        {
            if (revision.HasValue && revision.Value != Volatile.Read(ref _connectionRevision)) return;
            if (_connectionStatus == status)
            {
                return;
            }

            _connectionStatus = status;
        }

        try
        {
            ConnectionStatusChanged?.Invoke(status);
        }
        catch (Exception exception)
        {
            _logger.Warn(exception, "OBS connection status listener failed.");
        }
    }

    private void DisconnectQuietly(OBSWebsocket connection)
    {
        if (connection == null)
        {
            return;
        }

        try
        {
            connection.Disconnect();
        }
        catch (Exception exception)
        {
            _logger.Debug(exception, "Failed to disconnect OBS websocket.");
        }
    }

    private static string GetConnectionErrorMessage(Exception exception)
    {
        return string.IsNullOrWhiteSpace(exception.Message)
            ? exception.GetType().Name
            : exception.Message.ReplaceLineEndings(" ");
    }

    private static async Task<string> ProbeWebSocketEndpointAsync(string endpoint, int timeoutMilliseconds)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var endpointUri)
            || !endpointUri.Scheme.Equals(Uri.UriSchemeWs, StringComparison.OrdinalIgnoreCase))
        {
            return "Invalid OBS WebSocket URL.";
        }

        using var client = new ClientWebSocket();
        using var timeout = new CancellationTokenSource(timeoutMilliseconds);
        try
        {
            await client.ConnectAsync(endpointUri, timeout.Token).ConfigureAwait(false);
            return null;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            return $"Connection timed out after {timeoutMilliseconds} ms.";
        }
        catch (Exception exception)
        {
            return GetConnectionErrorMessage(exception);
        }
    }
}
