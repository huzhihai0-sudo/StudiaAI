namespace StudiaAI.Core;

public enum QuestionType { Unknown, SingleChoice, MultiChoice, TrueFalse, FillBlank, ShortAnswer }

public enum CaptureMode { VisionDirect, LocalOcr }

public sealed record QuestionOption(string Label, string Text);

public sealed record Question(
    string Stem,
    IReadOnlyList<QuestionOption> Options,
    QuestionType Type = QuestionType.Unknown,
    string? SourceUrl = null,
    string CaptureMethod = "manual",
    double Confidence = 1.0,
    byte[]? ImageBytes = null,
    string ImageMimeType = "image/png")
{
    public string Id { get; init; } = Guid.NewGuid().ToString();
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public bool HasImage => ImageBytes is { Length: > 0 };
}

/// <summary>AI 返回的结构化答案。不确定时 ConfidenceNote 必须说明,不得伪装确定。</summary>
public sealed record AnswerResult(
    string Answer,
    string Explanation,
    IReadOnlyList<string> KnowledgePoints,
    string ConfidenceNote,
    string RawText = "",
    TokenUsage? Usage = null);

/// <summary>仅当服务商返回 usage 时才有值;绝不估算或伪造。</summary>
public sealed record TokenUsage(int? PromptTokens, int? CompletionTokens, int? TotalTokens);

public sealed class ProviderConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "OmniRoute";
    /// <summary>由用户填写,不硬编码。例如 OmniRoute 的 http://host:port/v1</summary>
    public string BaseUrl { get; set; } = "";
    public string ModelId { get; set; } = "";
    /// <summary>可选独立视觉模型 ID；为空时复用 ModelId。</summary>
    public string VisionModelId { get; set; } = "";
    /// <summary>自定义老师角色提示词；为空时使用内置老师提示词。</summary>
    public string SystemPrompt { get; set; } = "";
    public CaptureMode CaptureMode { get; set; } = CaptureMode.VisionDirect;
    public bool UpscaleLowResImages { get; set; } = true;
    public string? ApiKey { get; set; }   // 仅内存;持久化走 ISecretStore
    public int TimeoutSeconds { get; set; } = 60;
    public bool SupportsStreaming { get; set; } = true;
    public bool IsDefault { get; set; }
    public double? Temperature { get; set; }
    public int? MaxTokens { get; set; }
}

public enum AiErrorKind { None, Unauthorized, RateLimited, ServerError, Timeout, Network, InvalidModel, EmptyResponse, BadRequest, Cancelled, NotConfigured, Incompatible }

public sealed class AiException : Exception
{
    public AiErrorKind Kind { get; }
    public int? StatusCode { get; }
    public AiException(AiErrorKind kind, string message, int? status = null, Exception? inner = null) : base(message, inner)
    { Kind = kind; StatusCode = status; }
}
