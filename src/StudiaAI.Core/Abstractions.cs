namespace StudiaAI.Core;

public interface IAiProvider
{
    string Name { get; }
    Task<string> TestConnectionAsync(CancellationToken ct);
    Task<string> TestVisionConnectionAsync(CancellationToken ct) => TestConnectionAsync(ct);
    /// <summary>流式产生文本增量;最终文本由调用方拼接后交给 AnswerParser。</summary>
    IAsyncEnumerable<StreamChunk> StreamAsync(Question q, CancellationToken ct);
}

public sealed record StreamChunk(string Delta, TokenUsage? Usage = null);

public interface ISecretStore
{
    void Set(string name, string secret);
    string? Get(string name);
    void Remove(string name);
    bool IsUnlocked { get; }
}

public interface IOcrProvider
{
    string Name { get; }
    Task<OcrResult> RecognizeAsync(byte[] png, CancellationToken ct);
}
public sealed record OcrResult(string Text, double Confidence);

public interface IScreenCapture
{
    /// <summary>用户手动触发。受保护/黑屏/权限拒绝必须抛 CaptureDeniedException,不得尝试绕过。</summary>
    Task<byte[]> CaptureRegionAsync(CancellationToken ct);
}
public sealed class CaptureDeniedException(string message) : Exception(message);
