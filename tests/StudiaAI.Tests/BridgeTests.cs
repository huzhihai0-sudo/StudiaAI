using System.Net;
using System.Net.Http.Headers;
using System.Text;
using StudiaAI.Core;
using StudiaAI.LocalBridge;
using Xunit;
namespace StudiaAI.Tests;

public class BridgeTests
{
    const string Ext = "chrome-extension://abcdefghijklmnop";
    static BridgeServer Mk(Func<Question, Task>? cb = null, BridgeOptions? o = null) => new(o ?? new BridgeOptions(), cb ?? (_ => Task.CompletedTask));

    [Fact] public void Validate_WebOrigin_Rejected() { var b = Mk(); Assert.Equal(403, b.Validate("POST", "/v1/question", "https://evil.com", b.Token, 10).Status); }
    [Fact] public void Validate_NoOrigin_Rejected() { var b = Mk(); Assert.Equal(403, b.Validate("POST", "/v1/question", null, b.Token, 10).Status); }
    [Fact] public void Validate_BadToken_Rejected() { var b = Mk(); Assert.Equal(401, b.Validate("POST", "/v1/question", Ext, "nope", 10).Status); }
    [Fact] public void Validate_NoToken_Rejected() { var b = Mk(); Assert.Equal(401, b.Validate("POST", "/v1/question", Ext, null, 10).Status); }
    [Fact] public void Validate_TooLarge_Rejected() { var b = Mk(); Assert.Equal(413, b.Validate("POST", "/v1/question", Ext, b.Token, 10_000_000).Status); }
    [Fact] public void Validate_UnknownPath_And_Method() { var b = Mk(); Assert.Equal(404, b.Validate("POST", "/admin", Ext, b.Token, 1).Status); Assert.Equal(404, b.Validate("DELETE", "/v1/question", Ext, b.Token, 1).Status); }
    [Fact] public void Validate_Ok() { var b = Mk(); Assert.Equal(200, b.Validate("POST", "/v1/question", Ext, b.Token, 100).Status); }
    [Fact] public void Token_IsRandomPerInstance() { Assert.NotEqual(Mk().Token, Mk().Token); Assert.Equal(64, Mk().Token.Length); }
    [Fact] public void RateLimit_Enforced_AndWindowSlides()
    {
        var t = DateTime.UtcNow; var b = Mk(null, new BridgeOptions { MaxRequestsPerMinute = 3 }); b.Now = () => t;
        for (int i = 0; i < 3; i++) Assert.Equal(200, b.Validate("GET", "/v1/ping", Ext, b.Token, 0).Status);
        Assert.Equal(429, b.Validate("GET", "/v1/ping", Ext, b.Token, 0).Status);
        t = t.AddSeconds(61); Assert.Equal(200, b.Validate("GET", "/v1/ping", Ext, b.Token, 0).Status);
    }
    [Fact] public void ToQuestion_Validates()
    {
        Assert.Null(BridgeServer.ToQuestion(new QuestionMessage("", null, null, null, null)));
        Assert.Null(BridgeServer.ToQuestion(new QuestionMessage(new string('x', 5000), null, null, null, null)));
        var q = BridgeServer.ToQuestion(new QuestionMessage("题", new() { new("a", "甲"), new(null, "乙") }, "singlechoice", "https://x.com/p?secret=1", 5))!;
        Assert.Equal("A", q.Options[0].Label); Assert.Equal("B", q.Options[1].Label); Assert.Equal("https://x.com/p", q.SourceUrl); Assert.Equal(1.0, q.Confidence);
        Assert.Null(BridgeServer.ToQuestion(new QuestionMessage("题", null, null, "javascript:alert(1)", null))!.SourceUrl);
    }

    static async Task<HttpResponseMessage> Post(BridgeServer b, string body, string? origin, string? token, string path = "/v1/question")
    {
        using var c = new HttpClient(); var r = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{b.Port}{path}") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (origin != null) r.Headers.TryAddWithoutValidation("Origin", origin); if (token != null) r.Headers.Add("X-Studia-Token", token);
        return await c.SendAsync(r);
    }
    [Fact] public async Task Http_EndToEnd_AcceptsValid_RejectsInvalid()
    {
        var got = new List<Question>(); using var b = Mk(q => { got.Add(q); return Task.CompletedTask; }); b.Start();
        var ok = await Post(b, "{\"stem\":\"下列哪个是质数\",\"options\":[{\"label\":\"A\",\"text\":\"4\"},{\"label\":\"B\",\"text\":\"7\"}]}", Ext, b.Token);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode); Assert.Single(got); Assert.Equal("browser-extension", got[0].CaptureMethod);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(b, "{}", "https://evil.com", b.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(b, "{}", Ext, "bad")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(b, "not json", Ext, b.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(b, "{\"stem\":\"\"}", Ext, b.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(b, "{}", Ext, b.Token, "/other")).StatusCode);
        Assert.Single(got);   // 被拒请求没有触发回调
    }
    [Fact] public async Task Http_OversizedBody_Rejected()
    {
        using var b = Mk(null, new BridgeOptions { MaxBodyBytes = 1024 }); b.Start();
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Post(b, new string('a', 5000), Ext, b.Token)).StatusCode);
    }
    [Fact] public void Bridge_BindsLoopbackOnly()
    {
        using var b = Mk(); b.Start();
        var listeners = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(e => e.Port == b.Port).ToList();
        Assert.NotEmpty(listeners); Assert.All(listeners, e => Assert.True(IPAddress.IsLoopback(e.Address)));
    }
}
