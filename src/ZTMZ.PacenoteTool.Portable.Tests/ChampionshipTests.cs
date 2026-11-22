using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using ZTMZ.PacenoteTool.Core.Championships;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public class ChampionshipTests
{
    [Theory]
    [InlineData("../secrets")]
    [InlineData("https://example.com/file")]
    [InlineData("/index.json")]
    [InlineData("a/%2e%2e/b")]
    [InlineData("a\\b")]
    public void RejectsPathsOutsideRepository(string path) => Assert.Throws<InvalidDataException>(() => ChampionshipRepository.ValidatePath(path));

    [Fact]
    public void HandlesUnicodeRepositoryPaths() => ChampionshipRepository.ValidatePath("championships/2026/赛历.jpg");

    [Fact]
    public void RejectsHtmlAndUnsupportedSchemas()
    {
        Assert.ThrowsAny<Exception>(() => ChampionshipRepository.Validate(Encoding.UTF8.GetBytes("<html>login</html>"),"catalog"));
        Assert.Throws<InvalidDataException>(() => ChampionshipRepository.Validate(Encoding.UTF8.GetBytes("{\"schemaVersion\":2,\"kind\":\"catalog\",\"championships\":[]}"),"catalog"));
    }

    [Fact]
    public void RejectsInconsistentStageArrays()
    {
        var json = """{"schemaVersion":1,"kind":"round","divisions":[{"id":"open","stageIds":["SS1"],"results":[{"driverId":"driver","stageTimesMs":[]}]}]}""";
        Assert.Throws<InvalidDataException>(() => ChampionshipRepository.Validate(Encoding.UTF8.GetBytes(json),"round"));
    }

    [Theory]
    [InlineData(null,"—")]
    [InlineData(0L,"00:00:00.000")]
    [InlineData(6428775L,"01:47:08.775")]
    [InlineData(90000000L,"25:00:00.000")]
    public void FormatsMissingAndLongDurations(long? value,string expected) => Assert.Equal(expected,ChampionshipViewModel.FormatTime(value));

    [Fact]
    public async Task UsesPinnedRevisionAndFallsBackToLastValidatedSnapshot()
    {
        var dir=Path.Combine(AppContext.BaseDirectory,"ztmz-champ-test-"+Guid.NewGuid());
        try
        {
            var handler=new FakeHandler();
            using var http=new HttpClient(handler);
            var repo=new ChampionshipRepository(dir,http);
            var catalog=await repo.OpenAsync(default);
            await repo.ConfirmSnapshotAsync(default);
            Assert.Equal("catalog",catalog["kind"]!.GetValue<string>());
            Assert.Contains(handler.Paths,p=>p.Contains("/raw/"+FakeHandler.Sha+"/index.json"));
            handler.Offline=true;
            var offline=new ChampionshipRepository(dir,http);
            await offline.OpenAsync(default);
            Assert.True(offline.IsOffline);
            Assert.Equal(FakeHandler.Sha,offline.Revision);
            await Assert.ThrowsAsync<IOException>(()=>offline.ReadAsync("missing.json","round",default));
        }
        finally { if(Directory.Exists(dir))Directory.Delete(dir,true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedNewCatalogDoesNotReplaceValidCache(bool unsupportedSchema)
    {
        var dir=Path.Combine(AppContext.BaseDirectory,"ztmz-champ-test-"+Guid.NewGuid());
        try
        {
            var handler=new FakeHandler();using var http=new HttpClient(handler);var repo=new ChampionshipRepository(dir,http);
            await repo.OpenAsync(default);
            await repo.ConfirmSnapshotAsync(default);
            handler.BadRevision=true; handler.UnsupportedSchema=unsupportedSchema;
            await repo.OpenAsync(default);
            Assert.True(repo.IsOffline);Assert.Equal(FakeHandler.Sha,repo.Revision);
        }
        finally { if(Directory.Exists(dir))Directory.Delete(dir,true); }
    }

    [Fact]
    public async Task UnconfirmedRevisionDoesNotReplaceOfflineDefault()
    {
        var dir=Path.Combine(AppContext.BaseDirectory,"ztmz-champ-test-"+Guid.NewGuid());
        try
        {
            var handler=new FakeHandler();using var http=new HttpClient(handler);var repo=new ChampionshipRepository(dir,http);
            await repo.OpenAsync(default);await repo.ConfirmSnapshotAsync(default);
            handler.NewGoodRevision=true;
            await repo.OpenAsync(default);
            Assert.Equal(new string('b',40),repo.Revision);
            // Simulate cancellation/failure before the new edition's results load.
            handler.Offline=true;
            await repo.OpenAsync(default);
            Assert.Equal(FakeHandler.Sha,repo.Revision);
        }
        finally { if(Directory.Exists(dir))Directory.Delete(dir,true); }
    }

    [Fact]
    public async Task StalledCatalogBodyFallsBackToCachedStandingsCatalog()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        try
        {
            var handler = new FakeHandler();
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(500) };
            var repository = new ChampionshipRepository(directory, client);
            await repository.OpenAsync(default);
            await repository.ConfirmSnapshotAsync(default);

            handler.StallBody = true;
            await repository.OpenAsync(default).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(repository.IsOffline);
            Assert.Equal(FakeHandler.Sha, repository.Revision);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task SubscriptionsTrackEachChampionshipAcrossRestartsAndOfflineReads()
    {
        using var directory = new TemporaryDirectoryForSubscriptions();
        using var client = new HttpClient(new SubscriptionFeed());
        var repo = new ChampionshipRepository(directory.Path, client);
        var follows = new ChampionshipSubscriptions(repo);
        foreach (var id in new[] { "one", "two", "unchanged" })
            follows.Set(id, FakeHandler.Sha, true);
        await follows.CheckAsync(default);

        follows = new ChampionshipSubscriptions(repo);
        Assert.True(follows.Unread("one"));
        Assert.True(follows.Unread("two"));
        Assert.False(follows.Unread("unchanged"));
        follows.Viewed("one", FakeHandler.Sha, offline: true);
        Assert.True(follows.Unread("one"));
        follows.Viewed("one", SubscriptionFeed.Head, offline: false);
        Assert.False(follows.Unread("one"));
        Assert.True(follows.HasUnread);
        follows.Set("two", SubscriptionFeed.Head, false);
        Assert.False(new ChampionshipSubscriptions(repo).HasUnread);
    }

    private sealed class TemporaryDirectoryForSubscriptions : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory().FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }

    private sealed class SubscriptionFeed : HttpMessageHandler
    {
        public static readonly string Head = new('b', 40);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var ids = new[] { "one", "two", "unchanged" };
            var path = request.RequestUri!.AbsolutePath;
            object document = path.EndsWith("/master") ? new { sha = Head } :
                path.EndsWith("/index.json") ? new { kind = "catalog", schemaVersion = 1,
                    championships = ids.Select(id => new { id, path = $"championships/{id}/championship.json" }) } :
                new { tree = ids.Select(id => new { path = $"championships/{id}", type = "tree",
                    sha = id == "unchanged" ? FakeHandler.Sha : path.Split('/')[^1] }) };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(document)) });
        }
    }

    private sealed class StalledBody : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        }
    }

    private sealed class FakeHandler:HttpMessageHandler
    {
        internal const string Sha="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        internal bool StallBody;
        internal bool Offline, BadRevision, UnsupportedSchema, NewGoodRevision;
        internal List<string> Paths=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Paths.Add(request.RequestUri!.AbsoluteUri);
            if (StallBody) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StalledBody()) });
            if(Offline)throw new HttpRequestException("offline");
            string body=request.RequestUri.AbsolutePath.Contains("/api/")
                ? "{\"sha\":\""+(BadRevision||NewGoodRevision?new string('b',40):Sha)+"\"}"
                : BadRevision ? UnsupportedSchema ? "{\"schemaVersion\":2,\"kind\":\"catalog\",\"championships\":[]}" : "<html>error</html>" : "{\"schemaVersion\":1,\"kind\":\"catalog\",\"championships\":[]}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body)});
        }
    }
}
