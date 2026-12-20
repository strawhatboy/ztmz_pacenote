using System.Net;
using System.Text;
using System.Text.Json;
using ZTMZ.PacenoteTool.Base;
using Xunit;

namespace ZTMZ.PacenoteTool.Portable.Tests;

public sealed class GiteeRepositoryFileTest
{
    private const string Revision = "1234567890abcdef1234567890abcdef12345678";
    private const string Root = "https://gitee.com/ztmz/";

    [Theory]
    [InlineData("game-mods", "repo.json", "master")]
    [InlineData("fonts", "repo.json", "master")]
    [InlineData("ztmz_audio_pkgs", "repo.json", "master")]
    [InlineData("ztmz_pacenote", "autoupdate.json", "master")]
    [InlineData("ztmz_pacenote", "autoupdate_beta.json", "master")]
    [InlineData("ztmz_pacenote", "src/ZTMZ.PacenoteTool.WpfGUI/更新记录beta.en-us.txt", "master")]
    [InlineData("avalonia_release", "autoupdate_beta.json", "master")]
    [InlineData("avalonia_release", "更新记录.txt", "master")]
    [InlineData("ztmz_championship", "season 1/第一站/info.json", Revision)]
    [InlineData("ztmz_championship", "images/logo.png", Revision)]
    public void MapsFileWithoutChangingRefOrPath(string repo, string path, string revision)
    {
        var raw = new Uri($"{Root}{repo}/raw/{revision}/{path}");
        var file = GiteeRepositoryFile.FromRawUri(raw);
        Assert.NotNull(file);
        Assert.Equal(path, file.Path);
        var expected = new Uri($"https://gitee.com/api/v5/repos/ztmz/{repo}/contents/{path}?ref={revision}");
        Assert.Equal(expected.AbsoluteUri, file.ContentsUri.AbsoluteUri);
    }

    [Theory]
    [InlineData(Root + "ztmz_audio_pkgs/releases/download/v1/sample.zpak")]
    [InlineData(Root + "ztmz_pacenote/releases/download/v1/setup.exe")]
    [InlineData(Root + "avalonia_release/releases/download/v1/setup.exe")]
    [InlineData(Root + "eawrc-cn-pak/releases/download/v1/sample.br")]
    [InlineData("https://gitee.com/api/v5/repos/ztmz/ztmz_championship/commits/master")]
    [InlineData("https://example.org/ztmz/fonts/raw/master/repo.json")]
    [InlineData("https://gitee.com/other/fonts/raw/master/repo.json")]
    [InlineData("http://gitee.com/ztmz/fonts/raw/master/repo.json")]
    [InlineData(Root + "unknown/raw/master/repo.json")]
    [InlineData(Root + "fonts/raw/custom/repo.json")]
    [InlineData(Root + "fonts/raw/master/repo.json?custom=1")]
    [InlineData(Root + "ztmz_championship/raw/master/sub%2Ffile.json")]
    public void LeavesOtherRequestsAlone(string url) =>
        Assert.False(RepositoryHttpReader.IsOfficialRawFile(new Uri(url)));

    [Theory]
    [InlineData("wrong.json", "base64", "YQ==")]
    [InlineData("repo.json", "text", "YQ==")]
    [InlineData("repo.json", "base64", "!!")]
    [InlineData("repo.json", "base64", "YWI=")]
    public void RejectsWrongFileInvalidEncodingOrOversizedPayload(string path, string encoding, string content)
    {
        var file = GiteeRepositoryFile.FromRawUri(new Uri(Root + "fonts/raw/master/repo.json"))!;
        var envelope = JsonSerializer.SerializeToUtf8Bytes(new { path, encoding, content });
        Assert.Throws<InvalidDataException>(() => file.Decode(envelope, 1));
    }

    [Fact]
    public async Task FailedRawFeedUsesApiThenRunsTheOriginalParser()
    {
        var handler = new FeedHandler();
        using var client = new HttpClient(handler);
        var data = await RepositoryHttpReader.GetAsync(client, Root + "ztmz_pacenote/raw/master/autoupdate.json",
            (content, token) => content.ReadAsStringAsync(token), default);
        Assert.Equal("release notes", data);
        Assert.Equal(5, handler.RawCalls);
        Assert.Equal(1, handler.ApiCalls);
    }

    private sealed class FeedHandler : HttpMessageHandler
    {
        public int RawCalls, ApiCalls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.Contains("/raw/"))
            {
                RawCalls++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
            }
            ApiCalls++;
            Assert.Equal("https://gitee.com/api/v5/repos/ztmz/ztmz_pacenote/contents/autoupdate.json?ref=master", request.RequestUri.AbsoluteUri);
            var content = Convert.ToBase64String(Encoding.UTF8.GetBytes("release notes"));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { path = "autoupdate.json", encoding = "base64", content }))
            });
        }
    }
}
