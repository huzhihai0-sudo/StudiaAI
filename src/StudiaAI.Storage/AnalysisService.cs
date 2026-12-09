using System.Diagnostics;
using System.Text;
using StudiaAI.Core;

namespace StudiaAI.Storage;

public enum AnalysisStatus { Started, Streaming, Completed, Cached, Duplicate, Failed, Cancelled }
public sealed record AnalysisEvent(AnalysisStatus Status, Question Question, string Fingerprint, string? PartialText = null, AnswerResult? Answer = null, string? Error = null);

/// <summary>编排:规范化 → 指纹去重 → (缓存|AI 流式) → 解析 → 入库 → 事件。事件驱动,无轮询。</summary>
public sealed class AnalysisService
{
    readonly Database _db; readonly Func<IAiProvider> _provider; readonly Func<string> _model;
    readonly QuestionGate _gate = new();
    CancellationTokenSource? _current;
    public event Action<AnalysisEvent>? Changed;

    public AnalysisService(Database db, Func<IAiProvider> provider, string modelLabel = "")
        : this(db, provider, () => modelLabel) { }

    public AnalysisService(Database db, Func<IAiProvider> provider, Func<string> modelLabelProvider)
    { _db = db; _provider = provider; _model = modelLabelProvider; _gate.Preload(db.AllFingerprints()); }

    public void Cancel() => _current?.Cancel();

    /// <param name="force">用户手动"重新分析":忽略去重与缓存。</param>
    public async Task SubmitAsync(Question q, bool force = false, CancellationToken external = default)
    {
        var fp = QuestionNormalizer.Fingerprint(q);
        if (!force)
        {
            var cached = _db.FindCachedAnswer(fp);
            if (cached != null) { Emit(new(AnalysisStatus.Cached, q, fp, Answer: cached)); return; }
            if (!_gate.TryAccept(q, false, out _)) { Emit(new(AnalysisStatus.Duplicate, q, fp)); return; }   // 同题正在处理中/刚处理过
        }
        else _gate.TryAccept(q, true, out _);

        var old = Interlocked.Exchange(ref _current, CancellationTokenSource.CreateLinkedTokenSource(external));
        old?.Cancel();
        var cts = _current!; var ct = cts.Token;
        Emit(new(AnalysisStatus.Started, q, fp));
        var sw = Stopwatch.StartNew(); var sb = new StringBuilder(); TokenUsage? usage = null;
        try
        {
            var p = _provider();
            await foreach (var c in p.StreamAsync(q, ct))
            {
                sb.Append(c.Delta); if (c.Usage != null) usage = c.Usage;
                Emit(new(AnalysisStatus.Streaming, q, fp, PartialText: sb.ToString()));
            }
            var ans = AnswerParser.Parse(sb.ToString(), usage);
            var qToSave = q;
            if (q.HasImage && (string.IsNullOrWhiteSpace(q.Stem) || q.Stem.StartsWith("[截图识图]", StringComparison.Ordinal)))
            {
                var summary = ExtractRecognizedStem(ans.Explanation);
                if (!string.IsNullOrWhiteSpace(summary)) qToSave = q with { Stem = summary };
            }
            _db.SaveResult(qToSave, fp, ans, p.Name, _model(), sw.ElapsedMilliseconds);
            Emit(new(AnalysisStatus.Completed, qToSave, fp, Answer: ans));
        }
        catch (OperationCanceledException) { _gate.Forget(fp); Emit(new(AnalysisStatus.Cancelled, q, fp)); }
        catch (AiException e) when (e.Kind == AiErrorKind.Cancelled) { _gate.Forget(fp); Emit(new(AnalysisStatus.Cancelled, q, fp)); }
        catch (AiException e)
        {
            _gate.Forget(fp);   // 失败不应永久去重,允许重试
            _db.Log("error", $"{e.Kind}: {e.Message}");
            Emit(new(AnalysisStatus.Failed, q, fp, Error: e.Message));
        }
    }

    static string ExtractRecognizedStem(string explanation)
    {
        if (string.IsNullOrWhiteSpace(explanation)) return "";
        const string marker = "【题干还原】";
        int idx = explanation.IndexOf(marker, StringComparison.Ordinal);
        if (idx < 0) return "";
        var rest = explanation[(idx + marker.Length)..].Trim();
        int next = rest.IndexOf('【');
        if (next > 0) rest = rest[..next].Trim();
        var oneLine = rest.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return oneLine.Length > 160 ? oneLine[..160] + "…" : oneLine;
    }

    void Emit(AnalysisEvent e) => Changed?.Invoke(e);
}
