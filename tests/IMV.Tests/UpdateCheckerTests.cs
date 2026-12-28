using IMV.Common;
using System.Net;
using System.Net.Http;

namespace IMV.Tests;

/// <summary>新しいバージョンの確認。実際の通信は行わない</summary>
[TestClass]
public class UpdateCheckerTests
{
    private sealed class FakeHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Request = request;
            return Task.FromResult(respond());
        }
    }

    private static FakeHandler Respond(string content, HttpStatusCode status = HttpStatusCode.OK)
        => new(() => new HttpResponseMessage(status) { Content = new StringContent(content) });

    [TestMethod]
    [DataRow("0.0.11", "0.0.11")]
    [DataRow("0.1.0", "0.1.0")]
    [DataRow("1.0", "1.0")]
    [DataRow("0.0.10", null)]
    [DataRow("0.0.10.0", null)]
    [DataRow("0.0.9", null)] // 文字列として比べると、0.0.10 より新しくなる
    public async Task 新しい場合だけバージョンを返す(string tag, string? expected)
    {
        var result = await UpdateChecker.FindNewVersionAsync(new Version(0, 0, 10, 0), Respond($$"""{ "tag_name": "{{tag}}", "name": "IMV" }"""));
        Assert.AreEqual(expected, result?.ToString());
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("<html></html>")]
    [DataRow("[]")]
    [DataRow("{}")]
    [DataRow("{ \"tag_name\": null }")]
    [DataRow("{ \"tag_name\": 1 }")]
    [DataRow("{ \"tag_name\": \"latest\" }")]
    public async Task 読み取れない応答は無視する(string content)
        => Assert.IsNull(await UpdateChecker.FindNewVersionAsync(new Version(0, 0, 1), Respond(content)));

    [TestMethod]
    public async Task 通信に失敗しても例外を発生させない()
    {
        var version = new Version(0, 0, 1);
        Assert.IsNull(await UpdateChecker.FindNewVersionAsync(version, Respond("""{ "tag_name": "9.0.0" }""", HttpStatusCode.Forbidden)));
        Assert.IsNull(await UpdateChecker.FindNewVersionAsync(version, new FakeHandler(() => throw new HttpRequestException("オフライン"))));
        Assert.IsNull(await UpdateChecker.FindNewVersionAsync(version, new FakeHandler(() => throw new TaskCanceledException("時間切れ"))));
    }

    [TestMethod]
    public async Task 利用者の情報を送らない()
    {
        var handler = Respond("{}");
        await UpdateChecker.FindNewVersionAsync(new Version(0, 0, 10), handler);
        Assert.AreEqual(UpdateChecker.ApiUrl, handler.Request!.RequestUri!.ToString());
        Assert.AreEqual("User-Agent: IMV", handler.Request.Headers.ToString().Trim());
    }
}
