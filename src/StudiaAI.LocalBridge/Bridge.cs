using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StudiaAI.Core;

namespace StudiaAI.LocalBridge;

public sealed record BridgeOptions
{
    public int Port { get; init; } = 0;                      // 0=随机端口
    public int MaxBodyBytes { get; init; } = 64 * 1024;
    public int MaxRequestsPerMinute { get; init; } = 30;
    /// <summary>允许的 Origin 前缀。扩展 content script 经 background 转发,Origin 为 chrome-extension://&lt;id&gt;。</summary>
    public IReadOnlyList<string> AllowedOriginPrefixes { get; init; } = new[] { "chrome-extension://", "moz-extension://" };
}

public sealed record QuestionMessage(string? Stem, List<OptionDto>? Options, string? Type, string? Url, double? Confidence);
public sealed record OptionDto(string? Label, string? Text);

/// <summary>
/// 本地桥:仅 127.0.0.1;每次启动随机会话令牌;校验 Origin / 令牌 / 消息大小 / 频率;只接受 POST /v1/question 与 GET /v1/ping。
/// </summary>
public sealed class BridgeServer : IDisposable
{
    readonly BridgeOptions _o; readonly HttpListener _l = new(); readonly CancellationTokenSource _cts = new();
    readonly Func<Question, Task> _onQuestion;
    readonly Queue<DateTime> _hits = new(); readonly object _lock = new();
    public string Token { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    public int Port { get; private set; }
    public Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    public BridgeServer(BridgeOptions o, Func<Question, Task> onQuestion) { _o = o; _onQuestion = onQuestion; }

    public void Start()
    {
        Port = _o.Port != 0 ? _o.Port : FreePort();
        _l.Prefixes.Add($"http://127.0.0.1:{Port}/");   // 只绑回环
        _l.Start();
        _ = Task.Run(Loop);
    }
    static int FreePort() { var t = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); t.Start(); var p = ((IPEndPoint)t.LocalEndpoint).Port; t.Stop(); return p; }

    async Task Loop()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _l.GetContextAsync(); } catch { break; }
            _ = Task.Run(() => Handle(ctx));
        }
    }

    /// <summary>可单测的纯校验逻辑。返回 (状态码, 说明)。</summary>
    public (int Status, string Msg) Validate(string method, string path, string? origin, string? token, long contentLength)
    {
        if (!(method == "POST" && path == "/v1/question") && !(method == "GET" && path == "/v1/ping")) return (404, "not found");
        if (origin == null || !_o.AllowedOriginPrefixes.Any(p => origin.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return (403, "origin not allowed");
        if (token == null || !FixedTimeEq(token, Token)) return (401, "bad token");
        if (contentLength > _o.MaxBodyBytes) return (413, "body too large");
        lock (_lock)
        {
            var now = Now();
            while (_hits.Count > 0 && now - _hits.Peek() > TimeSpan.FromMinutes(1)) _hits.Dequeue();
            if (_hits.Count >= _o.MaxRequestsPerMinute) return (429, "rate limited");
            _hits.Enqueue(now);
        }
        return (200, "ok");
    }
    static bool FixedTimeEq(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    public static Question? ToQuestion(QuestionMessage m)
    {
        if (m.Stem is not { Length: > 0 and <= 4000 }) return null;
        var opts = (m.Options ?? new()).Where(o => !string.IsNullOrWhiteSpace(o.Text)).Take(12)
            .Select((o, i) => new QuestionOption((o.Label ?? ((char)('A' + i)).ToString()).Trim().ToUpperInvariant()[..1], o.Text!.Trim()[..Math.Min(o.Text!.Trim().Length, 1000)])).ToList();
        var type = Enum.TryParse<QuestionType>(m.Type, true, out var t) ? t : QuestionType.Unknown;
        var url = Uri.TryCreate(m.Url, UriKind.Absolute, out var u) && (u.Scheme is "http" or "https") ? u.GetLeftPart(UriPartial.Path) : null;
        return new Question(m.Stem.Trim(), opts, type, url, "browser-extension", Math.Clamp(m.Confidence ?? 0.8, 0, 1));
    }

    async Task Handle(HttpListenerContext ctx)
    {
        var req = ctx.Request; var res = ctx.Response;
        try
        {
            var (st, msg) = Validate(req.HttpMethod, req.Url!.AbsolutePath, req.Headers["Origin"], req.Headers["X-Studia-Token"], req.ContentLength64);
            if (st == 200 && req.HttpMethod == "POST")
            {
                // 防止不带 Content-Length 的分块请求绕过大小限制:限量读取
                var buf = new byte[_o.MaxBodyBytes + 1]; int n = 0, r;
                while ((r = await req.InputStream.ReadAsync(buf.AsMemory(n, buf.Length - n))) > 0 && n < buf.Length) n += r;
                if (n > _o.MaxBodyBytes) { st = 413; msg = "body too large"; }
                else
                {
                    QuestionMessage? m = null;
                    try { m = JsonSerializer.Deserialize<QuestionMessage>(Encoding.UTF8.GetString(buf, 0, n), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); } catch { }
                    var q = m == null ? null : ToQuestion(m);
                    if (q == null) { st = 400; msg = "invalid question"; } else { await _onQuestion(q); msg = "accepted"; }
                }
            }
            res.StatusCode = st;
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { status = st, message = msg }));
            res.ContentType = "application/json"; await res.OutputStream.WriteAsync(body);
        }
        catch { try { res.StatusCode = 500; } catch { } }
        finally { try { res.Close(); } catch { } }
    }

    public void Dispose() { _cts.Cancel(); try { _l.Stop(); _l.Close(); } catch { } }
}
