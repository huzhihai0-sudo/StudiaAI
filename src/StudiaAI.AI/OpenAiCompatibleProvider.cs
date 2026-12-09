using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using StudiaAI.Core;

namespace StudiaAI.AI;

/// <summary>OpenAI-compatible Chat Completions 客户端:流式(SSE)、超时、取消、重试、错误归一化。</summary>
public sealed class OpenAiCompatibleProvider : IAiProvider
{
    readonly ProviderConfig _cfg; readonly HttpClient _http; readonly int _maxRetries; readonly TimeSpan _retryBase;
    public string Name => _cfg.Name;

    public OpenAiCompatibleProvider(ProviderConfig cfg, HttpClient? http = null, int maxRetries = 2, TimeSpan? retryBase = null)
    { _cfg = cfg; _http = http ?? new HttpClient(); _maxRetries = maxRetries; _retryBase = retryBase ?? TimeSpan.FromSeconds(1); }

    public static Uri BuildEndpoint(string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl)) throw new AiException(AiErrorKind.NotConfigured, "未配置 Base URL,请在设置中填写。");
        var u = baseUrl.Trim().TrimEnd('/');
        if (!u.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) u += "/chat/completions";
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new AiException(AiErrorKind.NotConfigured, "Base URL 格式无效。");
        return uri;
    }

    HttpRequestMessage Build(object body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(_cfg.BaseUrl))
        { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        if (!string.IsNullOrEmpty(_cfg.ApiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _cfg.ApiKey);
        return req;
    }

    object Body(string modelId, IEnumerable<object> messages, bool stream)
    {
        var d = new Dictionary<string, object?> { ["model"] = modelId, ["messages"] = messages, ["stream"] = stream };
        if (stream) d["stream_options"] = new { include_usage = true };
        if (_cfg.Temperature is { } t) d["temperature"] = t;
        if (_cfg.MaxTokens is { } m) d["max_tokens"] = m;
        return d;
    }

    string ResolveModel(bool vision)
    {
        var model = vision && !string.IsNullOrWhiteSpace(_cfg.VisionModelId)
            ? _cfg.VisionModelId.Trim()
            : _cfg.ModelId.Trim();
        if (string.IsNullOrWhiteSpace(model))
            throw new AiException(AiErrorKind.NotConfigured, vision ? "未配置视觉模型 ID（Vision Model ID / Model ID）。" : "未配置 Model ID。");
        return model;
    }

    string ResolveSystemPrompt(bool vision)
    {
        if (!string.IsNullOrWhiteSpace(_cfg.SystemPrompt))
            return _cfg.SystemPrompt.Trim();
        return vision ? AnswerParser.TeacherVisionSystemPrompt : AnswerParser.SystemPrompt;
    }

    // 1x1 像素合法 PNG，用于快速验证接口是否真正支持多模态 image_url
    const string TinyTestPngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a8b8AAAAASUVORK5CYII=";

    public async Task<string> TestConnectionAsync(CancellationToken ct)
    {
        var model = ResolveModel(vision: false);
        var msgs = new object[] { new { role = "user", content = "ping" } };
        var body = Body(model, msgs, false);
        using var resp = await SendWithRetryAsync(() => Build(body), HttpCompletionOption.ResponseContentRead, ct);
        var txt = await resp.Content.ReadAsStringAsync(ct);
        try { using var d = JsonDocument.Parse(txt); return d.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? ""; }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        { throw new AiException(AiErrorKind.Incompatible, "服务返回内容不符合 OpenAI Chat Completions 格式。", null, e); }
    }

    public async Task<string> TestVisionConnectionAsync(CancellationToken ct)
    {
        var model = ResolveModel(vision: true);
        var msgs = new object[]
        {
            new
            {
                role = "user",
                content = new object[]
                {
                    new { type = "text", text = "这是一张视觉接口连通性测试图，请只回复 OK。" },
                    new { type = "image_url", image_url = new { url = $"data:image/png;base64,{TinyTestPngBase64}" } }
                }
            }
        };
        var body = Body(model, msgs, false);
        using var resp = await SendWithRetryAsync(() => Build(body), HttpCompletionOption.ResponseContentRead, ct);
        var txt = await resp.Content.ReadAsStringAsync(ct);
        try { using var d = JsonDocument.Parse(txt); return d.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? ""; }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        { throw new AiException(AiErrorKind.Incompatible, "视觉接口返回内容不符合 OpenAI 多模态格式。", null, e); }
    }

    public async IAsyncEnumerable<StreamChunk> StreamAsync(Question q, [EnumeratorCancellation] CancellationToken ct)
    {
        bool vision = q.HasImage;
        var model = ResolveModel(vision);
        object userContent;
        if (vision)
        {
            var b64 = Convert.ToBase64String(q.ImageBytes!);
            var mime = string.IsNullOrWhiteSpace(q.ImageMimeType) ? "image/png" : q.ImageMimeType;
            var instruction = string.IsNullOrWhiteSpace(q.Stem) || q.Stem.StartsWith("[截图识图]", StringComparison.Ordinal)
                ? "请仔细识别图片中的题目，并作为老师完整解析、给出最终答案和核心知识点。"
                : $"请结合题目截图和以下补充说明，作为老师完整解析并作答：\n{AnswerParser.BuildUserPrompt(q)}";
            userContent = new object[]
            {
                new { type = "text", text = instruction },
                new { type = "image_url", image_url = new { url = $"data:{mime};base64,{b64}" } }
            };
        }
        else
        {
            userContent = AnswerParser.BuildUserPrompt(q);
        }

        var msgs = new object[]
        {
            new { role = "system", content = ResolveSystemPrompt(vision) },
            new { role = "user", content = userContent },
        };
        var body = Body(model, msgs, _cfg.SupportsStreaming);
        using var resp = await SendWithRetryAsync(() => Build(body), HttpCompletionOption.ResponseHeadersRead, ct);

        if (!_cfg.SupportsStreaming)
        {
            var txt = await resp.Content.ReadAsStringAsync(ct);
            string content; TokenUsage? u = null;
            try
            {
                using var d = JsonDocument.Parse(txt);
                content = d.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
                u = ReadUsage(d.RootElement);
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            { throw new AiException(AiErrorKind.Incompatible, "服务返回内容不符合 OpenAI 格式。", null, e); }
            yield return new StreamChunk(content, u); yield break;
        }

        using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var rd = new StreamReader(stream);
        bool any = false;
        while (true)
        {
            string? line;
            try { line = await rd.ReadLineAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw new AiException(AiErrorKind.Cancelled, "已取消"); }
            if (line == null) break;
            if (!line.StartsWith("data:")) continue;
            var data = line[5..].Trim();
            if (data == "[DONE]") break;
            string? delta = null; TokenUsage? usage = null;
            try
            {
                using var d = JsonDocument.Parse(data);
                usage = ReadUsage(d.RootElement);
                if (d.RootElement.TryGetProperty("choices", out var ch) && ch.GetArrayLength() > 0 &&
                    ch[0].TryGetProperty("delta", out var dl) && dl.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String)
                    delta = c.GetString();
            }
            catch (JsonException e) { throw new AiException(AiErrorKind.Incompatible, "流式数据格式无法解析。", null, e); }
            if (!string.IsNullOrEmpty(delta)) { any = true; yield return new StreamChunk(delta, usage); }
            else if (usage != null) yield return new StreamChunk("", usage);
        }
        if (!any) throw new AiException(AiErrorKind.EmptyResponse, "模型返回空内容");
    }

    static TokenUsage? ReadUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) return null;   // 没有就是 null,不伪造
        int? G(string n) => u.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
        return new TokenUsage(G("prompt_tokens"), G("completion_tokens"), G("total_tokens"));
    }

    async Task<HttpResponseMessage> SendWithRetryAsync(Func<HttpRequestMessage> make, HttpCompletionOption opt, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _cfg.TimeoutSeconds)));
            HttpResponseMessage? resp = null;
            try
            {
                resp = await _http.SendAsync(make(), opt, linked.Token);
                if (resp.IsSuccessStatusCode) return resp;
                var err = await MapAsync(resp);
                bool retry = err.Kind is AiErrorKind.RateLimited or AiErrorKind.ServerError && attempt < _maxRetries;
                var wait = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromMilliseconds(_retryBase.TotalMilliseconds * Math.Pow(2, attempt));
                resp.Dispose();
                if (!retry) throw err;
                await Task.Delay(wait, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { resp?.Dispose(); throw new AiException(AiErrorKind.Cancelled, "已取消"); }
            catch (OperationCanceledException) { resp?.Dispose(); throw new AiException(AiErrorKind.Timeout, $"请求超时({_cfg.TimeoutSeconds}秒)。"); }
            catch (HttpRequestException e)
            {
                resp?.Dispose();
                if (attempt < _maxRetries) { await Task.Delay(TimeSpan.FromMilliseconds(_retryBase.TotalMilliseconds * Math.Pow(2, attempt)), ct); continue; }
                throw new AiException(AiErrorKind.Network, "网络错误:无法连接到服务。", null, e);
            }
        }
    }

    static async Task<AiException> MapAsync(HttpResponseMessage r)
    {
        string body = ""; try { body = await r.Content.ReadAsStringAsync(); } catch { }
        var snippet = LogSanitizer.Redact(body.Length > 300 ? body[..300] : body);
        int s = (int)r.StatusCode;
        return s switch
        {
            401 or 403 => new AiException(AiErrorKind.Unauthorized, "API Key 无效或无权限(401/403)。", s),
            429 => new AiException(AiErrorKind.RateLimited, "请求过于频繁或额度用尽(429)。", s),
            404 => new AiException(AiErrorKind.InvalidModel, $"接口地址或模型不存在(404)。{snippet}", s),
            400 when body.Contains("model", StringComparison.OrdinalIgnoreCase) => new AiException(AiErrorKind.InvalidModel, $"模型无效(400)。{snippet}", s),
            >= 400 and < 500 => new AiException(AiErrorKind.BadRequest, $"请求被拒绝({s})。{snippet}", s),
            >= 500 => new AiException(AiErrorKind.ServerError, $"服务端错误({s})。", s),
            _ => new AiException(AiErrorKind.BadRequest, $"HTTP {s}", s),
        };
    }
}

/// <summary>Mock:用于离线测试与演示;不访问网络。</summary>
public sealed class MockProvider : IAiProvider
{
    public string Name => "Mock";
    public Func<Question, string> Responder { get; set; } = q =>
        "{\"answer\":\"(模拟)\",\"explanation\":\"这是 Mock 提供商的演示输出。\",\"knowledge_points\":[\"演示\"],\"confidence_note\":\"模拟数据,非真实模型\"}";
    public Task<string> TestConnectionAsync(CancellationToken ct) => Task.FromResult("mock-ok");
    public async IAsyncEnumerable<StreamChunk> StreamAsync(Question q, [EnumeratorCancellation] CancellationToken ct)
    {
        var text = Responder(q);
        for (int i = 0; i < text.Length; i += 12)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(1, ct);
            yield return new StreamChunk(text.Substring(i, Math.Min(12, text.Length - i)));
        }
    }
}
