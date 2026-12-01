using System.Net;
using System.Net.Sockets;
using NLog;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;
using ZTMZ.PacenoteTool.Codemasters;
using ZTMZ.PacenoteTool.Core;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class CodemastersPluginTest
{
    [Fact]
    public void Dr2UsesItsOwnStageCatalog()
    {
        var helper = DRHelper.Instance;
        Assert.Single(helper.ItineraryMap_DR2["10699.96"]);
        Assert.Equal("DE_ Baumholder_ Ruschberg",
            helper.GetItinerary(new DirtRally2(), "10699.96", 814.2765f));
    }

    [Fact]
    public void Loader_CreatesAllCodemastersGameProvidersFromPortableAssembly()
    {
        var games = GamePluginLoader.Load(
            [typeof(DirtRally2).Assembly.Location],
            LogManager.GetCurrentClassLogger());

        var expectedGameNames = new[]
        {
            DirtRally.GameName,
            DirtRally2.GameName,
            WRC.GameName
        }.Order().ToArray();

        Assert.Equal(
            expectedGameNames,
            games.Select(game => game.Name).Order().ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirtMemoryReaderStartsWithAnOccupiedLegacyPort(bool dr2)
    {
        using var occupied = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        IGame game = dr2 ? new DirtRally2() : new DirtRally();
        Assert.False(game.DefaultGameConfigurations.ContainsKey(UdpGameConfig.Name));
        game.GameConfigurations = new(game.GameConfigurations) { [UdpGameConfig.Name] = new UdpGameConfig
            { Port = ((IPEndPoint)occupied.Client.LocalEndPoint!).Port, IPAddress = "127.0.0.1" } };
        Assert.True(game.GamePrerequisiteChecker.CheckPrerequisites(game).IsOK);
        var reader = Assert.IsAssignableFrom<DirtMemoryGameDataReader>(game.GameDataReader);
        try { Assert.True(reader.Initialize(game)); }
        finally { reader.Uninitialize(game); }
    }

}
