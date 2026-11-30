using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.WebDashboard;

internal static class LiquidGlassFixture
{
    // Serve the dashboard from the unpacked release. The pixel test controls
    // engine severity over stdin so all states use the same renderer instance.
    internal static async Task RunAsync(string packageRoot)
    {
        File.WriteAllText(Config.CONFIG_FILE, "{}");
        var packages = Path.Combine(packageRoot, "dashboards");
        var glass = new WebDashboardCatalog().Load(packages).Single(item => item.Id == "liquid_glass");
        var settings = new Dictionary<string, object>(glass.GetSettings())
        {
            ["dashboards.settings.size"] = 0.65,
            ["dashboards.settings.positionV"] = 0,
            ["dashboards.settings.positionH"] = 0
        };
        var dashboard = new WebDashboardDefinition
        {
            Id = glass.Id, Name = glass.Name, PackagePath = glass.PackagePath,
            SupportsWebDashboardClientLua = glass.SupportsWebDashboardClientLua,
            SettingsProvider = () => settings, OutputTargetProvider = () => DashboardOutputTarget.Overlay
        };
        using var server = new WebDashboardRuntime();
        server.Start(new(packages, packageRoot, 0, 30, SupportsNativeOverlay: true,
            OutputTarget: DashboardOutputTarget.Overlay, LoopbackOnly: true), [dashboard]);
        if (server.Status.Port <= 0) throw new InvalidOperationException("Could not start the dashboard server.");
        Console.WriteLine($"PORT {server.Status.Port}");
        var data = new GameData { Gear = 3, Speed = 80, RPM = 3200 };
        var context = new GameContext { GameState = 3 };
        var command = Task.Run(Console.ReadLine);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(33));
        while (await timer.WaitForNextTickAsync())
        {
            if (command.IsCompleted)
            {
                var state = await command;
                if (state is null or "quit") return;
                data.CarDamage = state switch
                {
                    "unavailable" => null,
                    "healthy" or "severe" => CarDamageSnapshot.Unavailable("DR2") with
                    {
                        Dashboard = new() { IsAvailable = true, EngineAvailable = true, EngineSeverity = state == "severe" ? 3 : 0 }
                    },
                    _ => throw new ArgumentException($"Unknown engine damage state: {state}")
                };
                command = Task.Run(Console.ReadLine);
            }
            await server.PublishTelemetryAsync(data, context);
        }
    }
}
