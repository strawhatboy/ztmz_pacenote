using ZTMZ.PacenoteTool.Core;

namespace ZTMZ.PacenoteTool.WebDashboard;

public sealed class WebDashboardGameSessionBridge : IDisposable
{
    private readonly DashboardGameSessionContext session;
    public WebDashboardGameSessionBridge(ZTMZPacenoteTool tool, WebDashboardRuntime dashboard)
    {
        ArgumentNullException.ThrowIfNull(dashboard);
        var context = new GameContext();
        session = new(tool, context, (_, data) => dashboard.PublishTelemetry(data, context));
    }
    public GameContext Context => session.Context;
    public void Dispose() => session.Dispose();
}
