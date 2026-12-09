namespace StudiaAI.Core;

/// <summary>去重 + 防抖 + 取消。事件驱动:Submit 只在新指纹或用户强制重新分析时放行。</summary>
public sealed class QuestionGate
{
    readonly HashSet<string> _seen = new();
    readonly object _lock = new();
    public bool TryAccept(Question q, bool force, out string fingerprint)
    {
        fingerprint = QuestionNormalizer.Fingerprint(q);
        lock (_lock) { return force ? _seen.Add(fingerprint) | true : _seen.Add(fingerprint); }
    }
    public void Preload(IEnumerable<string> fps) { lock (_lock) foreach (var f in fps) _seen.Add(f); }
    public void Forget(string fp) { lock (_lock) _seen.Remove(fp); }
}

/// <summary>可注入时钟的防抖器:连续触发只执行最后一次。</summary>
public sealed class Debouncer : IDisposable
{
    readonly TimeSpan _delay; CancellationTokenSource? _cts;
    public Debouncer(TimeSpan delay) => _delay = delay;
    public void Trigger(Func<Task> action)
    {
        var cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _cts, cts)?.Cancel();
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(_delay, cts.Token); if (cts.IsCancellationRequested) return; await action(); }   // 延时结束瞬间被新触发取消时不再执行
            catch (OperationCanceledException) { }
        });
    }
    public void Dispose() => _cts?.Cancel();
}
