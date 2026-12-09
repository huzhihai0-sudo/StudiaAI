using StudiaAI.AI;
using StudiaAI.Core;
using StudiaAI.Storage;
using Xunit;
namespace StudiaAI.Tests;

public class StorageTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "studia_db_" + Guid.NewGuid().ToString("N"));
    string P => Path.Combine(_dir, "中文 空格", "studia.db");   // 路径含中文和空格
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }
    static Question Q(string s = "2+2等于几") => new(s, new[] { new QuestionOption("A", "3"), new QuestionOption("B", "4") });
    static AnswerResult A() => new("B", "因为2+2=4", new[] { "加法" }, "无");

    [Fact] public void Migration_Idempotent_And_Versioned()
    {
        using var d = new Database(P); d.Migrate(); d.Migrate(); Assert.Equal(1, d.SchemaVersion());
    }
    [Fact] public void Persists_AcrossRestart()
    {
        var q = Q(); var fp = QuestionNormalizer.Fingerprint(q);
        using (var d = new Database(P)) { d.Migrate(); d.SaveResult(q, fp, A(), "p", "m", 12); }
        using var d2 = new Database(P); d2.Migrate();
        Assert.Equal("B", d2.FindCachedAnswer(fp)!.Answer); Assert.Single(d2.History()); Assert.Contains(fp, d2.AllFingerprints());
    }
    [Fact] public void NullUsage_StoredAsNull()
    {
        using var d = new Database(P); d.Migrate(); d.SaveResult(Q(), "fp1", A(), "p", "m", 1);
        using var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={P}"); c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT TotalTokens FROM Answers"; Assert.Equal(DBNull.Value, cmd.ExecuteScalar());
    }
    [Fact] public void Provider_NoPlaintextKey_InDbFile()
    {
        using (var d = new Database(P)) { d.Migrate(); d.SaveProvider(new ProviderConfig { Name = "o", BaseUrl = "http://h/v1", ModelId = "m", ApiKey = "sk-DBLEAKCHECK-999" }); d.Log("info", "key sk-DBLEAKCHECK-999 used"); }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var bytes = File.ReadAllBytes(P); Assert.DoesNotContain("DBLEAKCHECK", System.Text.Encoding.UTF8.GetString(bytes));
    }
    [Fact] public void Delete_And_Export()
    {
        using var d = new Database(P); d.Migrate(); d.SaveResult(Q(), "f", A(), "p", "m", 1);
        Assert.Contains("2+2", d.ExportJson()); d.DeleteAllHistory(); Assert.Empty(d.History());
    }
    [Fact] public void Settings_RoundTrip() { using var d = new Database(P); d.Migrate(); d.SaveSetting("theme", "dark"); d.SaveSetting("theme", "light"); Assert.Equal("light", d.GetSetting("theme")); }
    [Fact] public void Corrupt_Db_Throws_Clearly()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(P)!); File.WriteAllText(P, "this is not sqlite");
        using var d = new Database(P); Assert.ThrowsAny<Microsoft.Data.Sqlite.SqliteException>(() => d.Migrate());
    }

    [Fact] public async Task Service_DedupesSameQuestion_ProviderCalledOnce()
    {
        using var d = new Database(P); d.Migrate(); int calls = 0;
        var mock = new MockProvider(); var inner = mock.Responder; mock.Responder = q => { calls++; return inner(q); };
        var svc = new AnalysisService(d, () => mock); var events = new List<AnalysisEvent>(); svc.Changed += events.Add;
        await svc.SubmitAsync(Q()); await svc.SubmitAsync(Q("  第3题 2+2等于几?? "));
        Assert.Equal(1, calls); Assert.Contains(events, e => e.Status == AnalysisStatus.Cached || e.Status == AnalysisStatus.Duplicate);
        await svc.SubmitAsync(Q(), force: true); Assert.Equal(2, calls);   // 手动重新分析
    }
    [Fact] public async Task Service_Failure_AllowsRetry_NotCached()
    {
        using var d = new Database(P); d.Migrate(); bool fail = true;
        var svc = new AnalysisService(d, () => new FlakyProvider(() => fail)); var ev = new List<AnalysisEvent>(); svc.Changed += ev.Add;
        await svc.SubmitAsync(Q()); Assert.Contains(ev, e => e.Status == AnalysisStatus.Failed);
        fail = false; await svc.SubmitAsync(Q()); Assert.Contains(ev, e => e.Status == AnalysisStatus.Completed);
    }
    [Fact] public async Task Service_Cancel_EmitsCancelled()
    {
        using var d = new Database(P); d.Migrate(); var cts = new CancellationTokenSource(); cts.Cancel();
        var svc = new AnalysisService(d, () => new MockProvider()); var ev = new List<AnalysisEvent>(); svc.Changed += ev.Add;
        await svc.SubmitAsync(Q(), false, cts.Token); Assert.Contains(ev, e => e.Status == AnalysisStatus.Cancelled);
    }
    [Fact] public async Task Service_ConcurrentSameQuestion_OnlyOneRequest()
    {
        using var d = new Database(P); d.Migrate(); int calls = 0;
        var mock = new MockProvider(); var inner = mock.Responder; mock.Responder = q => { Interlocked.Increment(ref calls); return inner(q); };
        var svc = new AnalysisService(d, () => mock);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => svc.SubmitAsync(Q())));
        Assert.Equal(1, calls);
    }
    sealed class FlakyProvider(Func<bool> fail) : IAiProvider
    {
        public string Name => "flaky";
        public Task<string> TestConnectionAsync(CancellationToken ct) => Task.FromResult("ok");
        public async IAsyncEnumerable<StreamChunk> StreamAsync(Question q, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            if (fail()) throw new AiException(AiErrorKind.Network, "down");
            yield return new StreamChunk("{\"answer\":\"B\",\"explanation\":\"e\",\"knowledge_points\":[],\"confidence_note\":\"无\"}");
        }
    }
}
