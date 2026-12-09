using System.Net;
using System.Text;
using StudiaAI.AI;
using StudiaAI.Core;
using Xunit;
namespace StudiaAI.Tests;

sealed class StubHandler(Func<HttpRequestMessage, int, HttpResponseMessage> f) : HttpMessageHandler
{
    public int Calls; public string? LastBody; public string? LastAuth; public Uri? LastUri;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        Calls++; LastUri = r.RequestUri; LastAuth = r.Headers.Authorization?.ToString();
        LastBody = r.Content == null ? null : await r.Content.ReadAsStringAsync(ct);
        return f(r, Calls);
    }
}

public class AiTests
{
    static Question Q() => new("2+2等于几?", new[] { new QuestionOption("A", "3"), new QuestionOption("B", "4") });
    static ProviderConfig Cfg(bool stream = true) => new() { Name = "t", BaseUrl = "http://x/v1", ModelId = "m", ApiKey = "sk-test-key-123456", TimeoutSeconds = 5, SupportsStreaming = stream };
    static HttpResponseMessage Sse(params string[] data) =>
        new(HttpStatusCode.OK) { Content = new StringContent(string.Concat(data.Select(d => $"data: {d}\n\n")) + "data: [DONE]\n\n", Encoding.UTF8, "text/event-stream") };
    static string Chunk(string t) => "{\"choices\":[{\"delta\":{\"content\":" + System.Text.Json.JsonSerializer.Serialize(t) + "}}]}";
    static async Task<(string text, TokenUsage? usage)> Collect(IAiProvider p, CancellationToken ct = default)
    { var sb = new StringBuilder(); TokenUsage? u = null; await foreach (var c in p.StreamAsync(Q(), ct)) { sb.Append(c.Delta); if (c.Usage != null) u = c.Usage; } return (sb.ToString(), u); }

    [Theory] [InlineData("http://h:1/v1", "http://h:1/v1/chat/completions")] [InlineData("http://h:1/v1/", "http://h:1/v1/chat/completions")] [InlineData("https://h/v1/chat/completions", "https://h/v1/chat/completions")]
    public void Endpoint_Built(string i, string o) => Assert.Equal(o, OpenAiCompatibleProvider.BuildEndpoint(i).ToString());
    [Fact] public void Endpoint_Empty_NotConfigured() => Assert.Equal(AiErrorKind.NotConfigured, Assert.Throws<AiException>(() => OpenAiCompatibleProvider.BuildEndpoint(" ")).Kind);

    [Fact] public async Task Mock_Streams_And_Parses()
    {
        var (t, _) = await Collect(new MockProvider()); Assert.Equal("(模拟)", AnswerParser.Parse(t).Answer);
    }
    [Fact] public async Task Mock_Cancel()
    {
        var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Collect(new MockProvider(), cts.Token));
    }
    [Fact] public async Task Stream_Concatenates_And_SendsAuth()
    {
        var h = new StubHandler((_, _) => Sse(Chunk("{\"ans"), Chunk("wer\":\"B\"}")));
        var (t, u) = await Collect(new OpenAiCompatibleProvider(Cfg(), new HttpClient(h)));
        Assert.Equal("{\"answer\":\"B\"}", t); Assert.Null(u);   // 服务没返回 usage → 不伪造
        Assert.Equal("Bearer sk-test-key-123456", h.LastAuth); Assert.Contains("\"stream\":true", h.LastBody);
    }
    [Fact] public async Task Usage_ReturnedOnlyWhenProvided()
    {
        var h = new StubHandler((_, _) => Sse(Chunk("ok"), "{\"choices\":[],\"usage\":{\"prompt_tokens\":5,\"completion_tokens\":2,\"total_tokens\":7}}"));
        var (_, u) = await Collect(new OpenAiCompatibleProvider(Cfg(), new HttpClient(h))); Assert.Equal(7, u!.TotalTokens);
    }
    [Fact] public async Task NonStreaming_Works()
    {
        var h = new StubHandler((_, _) => new(HttpStatusCode.OK) { Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"hi\"}}]}") });
        var (t, _) = await Collect(new OpenAiCompatibleProvider(Cfg(false), new HttpClient(h))); Assert.Equal("hi", t);
    }
    [Theory] [InlineData(401, AiErrorKind.Unauthorized)] [InlineData(404, AiErrorKind.InvalidModel)] [InlineData(422, AiErrorKind.BadRequest)]
    public async Task HttpErrors_Mapped_NoRetry(int code, AiErrorKind kind)
    {
        var h = new StubHandler((_, _) => new((HttpStatusCode)code) { Content = new StringContent("err") });
        var e = await Assert.ThrowsAsync<AiException>(() => Collect(new OpenAiCompatibleProvider(Cfg(), new HttpClient(h), 2, TimeSpan.FromMilliseconds(1))));
        Assert.Equal(kind, e.Kind); Assert.Equal(1, h.Calls);
    }
    [Fact] public async Task RateLimit429_RetriesThenSucceeds()
    {
        var h = new StubHandler((_, n) => n < 3 ? new((HttpStatusCode)429) : Sse(Chunk("ok")));
        var (t, _) = await Collect(new OpenAiCompatibleProvider(Cfg(), new HttpClient(h), 2, TimeSpan.FromMilliseconds(1)));
        Assert.Equal("ok", t); Assert.Equal(3, h.Calls);
    }
    [Fact] public async Task RateLimit429_ExhaustsRetries()
    {
        var h = new StubHandler((_, _) => new((HttpStatusCode)429));
        var e = await Assert.ThrowsAsync<AiException>(() => Collect(new OpenAiCompatibleProvider(Cfg(), new HttpClient(h), 2, TimeSpan.FromMilliseconds(1))));
        Assert.Equal(AiErrorKind.RateLimited, e.Kind); Assert.Equal(3, h.Calls);
    }
    [Fact] public async Task Server5xx_Retries()
    {
        var h = new StubHandler((_, _) => new(HttpStatusCode.BadGateway));
        var e = await Assert.ThrowsAsync<AiException>(() => Collect(new OpenAiCompatibleProvider(Cfg(), new HttpClient(h), 1, TimeSpan.FromMilliseconds(1))));
        Assert.Equal(AiErrorKind.ServerError, e.Kind); Assert.Equal(2, h.Calls);
    }
    [Fact] public async Task Timeout_Mapped()
    {
        var h = new StubHandler((_, _) => { Thread.Sleep(2500); return Sse(Chunk("x")); });
        var c = Cfg(); c.TimeoutSeconds = 1;
        var h2 = new SlowHandler();
        var e = await Assert.ThrowsAsync<AiException>(() => Collect(new OpenAiCompatibleProvider(c, new HttpClient(h2), 0)));
        Assert.Equal(AiErrorKind.Timeout, e.Kind);
    }
    sealed class SlowHandler : HttpMessageHandler { protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { await Task.Delay(10000, ct); return new(HttpStatusCode.OK); } }
    sealed class ThrowHandler : HttpMessageHandler { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => throw new HttpRequestException("down"); }
    [Fact] public async Task Network_Mapped()
    {
        var e = await Assert.ThrowsAsync<AiException>(() => Collect(new OpenAiCompatibleProvider(Cfg(), new HttpClient(new ThrowHandler()), 1, TimeSpan.FromMilliseconds(1))));
        Assert.Equal(AiErrorKind.Network, e.Kind);
    }
    [Fact] public async Task UserCancel_Mapped()
    {
        var cts = new CancellationTokenSource(200);
        var e = await Assert.ThrowsAsync<AiException>(() => Collect(new OpenAiCompatibleProvider(Cfg(), new HttpClient(new SlowHandler()), 0), cts.Token));
        Assert.Equal(AiErrorKind.Cancelled, e.Kind);
    }
    [Fact] public async Task EmptyStream_Mapped()
    {
        var h = new StubHandler((_, _) => Sse());
        var e = await Assert.ThrowsAsync<AiException>(() => Collect(new OpenAiCompatibleProvider(Cfg(), new HttpClient(h))));
        Assert.Equal(AiErrorKind.EmptyResponse, e.Kind);
    }
    [Fact] public async Task GarbageStream_Incompatible()
    {
        var h = new StubHandler((_, _) => Sse("not json"));
        var e = await Assert.ThrowsAsync<AiException>(() => Collect(new OpenAiCompatibleProvider(Cfg(), new HttpClient(h))));
        Assert.Equal(AiErrorKind.Incompatible, e.Kind);
    }
    [Fact] public async Task TestConnection_Ok_And_Incompatible()
    {
        var ok = new StubHandler((_, _) => new(HttpStatusCode.OK) { Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"pong\"}}]}") });
        Assert.Equal("pong", await new OpenAiCompatibleProvider(Cfg(), new HttpClient(ok)).TestConnectionAsync(default));
        var bad = new StubHandler((_, _) => new(HttpStatusCode.OK) { Content = new StringContent("<html>") });
        var e = await Assert.ThrowsAsync<AiException>(() => new OpenAiCompatibleProvider(Cfg(), new HttpClient(bad)).TestConnectionAsync(default));
        Assert.Equal(AiErrorKind.Incompatible, e.Kind);
    }
    [Fact] public async Task ErrorMessage_DoesNotLeakKey()
    {
        var h = new StubHandler((_, _) => new(HttpStatusCode.BadRequest) { Content = new StringContent("bad model; Bearer sk-leaky-1234567890") });
        var e = await Assert.ThrowsAsync<AiException>(() => Collect(new OpenAiCompatibleProvider(Cfg(), new HttpClient(h))));
        Assert.DoesNotContain("leaky-1234567890", e.Message);
    }
}
