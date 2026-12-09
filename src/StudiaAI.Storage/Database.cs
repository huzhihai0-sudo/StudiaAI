using Microsoft.Data.Sqlite;
using StudiaAI.Core;

namespace StudiaAI.Storage;

public sealed record HistoryItem(string QuestionId, string Fingerprint, string Stem, string OptionsJson, string Answer, string Explanation, string Status, long LatencyMs, DateTimeOffset CreatedAt);

/// <summary>SQLite 仓库 + 迁移。API Key 永不入库。</summary>
public sealed class Database : IDisposable
{
    readonly string _cs;
    SqliteConnection? _keep;
    public Database(string path)
    {
        if (path != ":memory:") Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _cs = path == ":memory:" ? "Data Source=file:studia_mem?mode=memory&cache=shared" : $"Data Source={path}";
        if (path == ":memory:") { _keep = new SqliteConnection(_cs); _keep.Open(); }
    }
    SqliteConnection Open() { var c = new SqliteConnection(_cs); c.Open(); return c; }

    static readonly (int V, string Sql)[] Migrations =
    {
        (1, @"CREATE TABLE Questions(Id TEXT PRIMARY KEY, Fingerprint TEXT NOT NULL, Stem TEXT NOT NULL, OptionsJson TEXT NOT NULL,
               QuestionType TEXT, SourceUrl TEXT, CaptureMethod TEXT, Confidence REAL, CreatedAt TEXT NOT NULL);
              CREATE UNIQUE INDEX IX_Q_Fp ON Questions(Fingerprint);
              CREATE TABLE Answers(Id TEXT PRIMARY KEY, QuestionId TEXT NOT NULL REFERENCES Questions(Id) ON DELETE CASCADE,
               ProviderName TEXT, ModelId TEXT, AnswerText TEXT, Explanation TEXT, KnowledgePoints TEXT, ConfidenceNote TEXT,
               PromptTokens INTEGER, CompletionTokens INTEGER, TotalTokens INTEGER, LatencyMs INTEGER, Status TEXT, CreatedAt TEXT NOT NULL);
              CREATE TABLE Providers(Id TEXT PRIMARY KEY, Name TEXT, BaseUrl TEXT, ModelId TEXT, IsDefault INTEGER,
               TimeoutSeconds INTEGER, SupportsStreaming INTEGER, ApiKeySecretRef TEXT);
              CREATE TABLE Settings(Key TEXT PRIMARY KEY, Value TEXT);
              CREATE TABLE RequestLogs(Id INTEGER PRIMARY KEY AUTOINCREMENT, At TEXT, Level TEXT, Message TEXT);"),
        (2, @"ALTER TABLE Providers ADD COLUMN VisionModelId TEXT NOT NULL DEFAULT '';
              ALTER TABLE Providers ADD COLUMN SystemPrompt TEXT NOT NULL DEFAULT '';
              ALTER TABLE Providers ADD COLUMN CaptureMode TEXT NOT NULL DEFAULT 'VisionDirect';
              ALTER TABLE Providers ADD COLUMN UpscaleLowResImages INTEGER NOT NULL DEFAULT 1;"),
    };

    public void Migrate()
    {
        using var c = Open();
        Exec(c, "CREATE TABLE IF NOT EXISTS SchemaMigrations(Version INTEGER PRIMARY KEY, AppliedAt TEXT)");
        int cur = Convert.ToInt32(Scalar(c, "SELECT COALESCE(MAX(Version),0) FROM SchemaMigrations"));
        foreach (var (v, sql) in Migrations.Where(m => m.V > cur).OrderBy(m => m.V))
        {
            using var tx = c.BeginTransaction();
            using var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = sql; cmd.ExecuteNonQuery();
            cmd.CommandText = "INSERT INTO SchemaMigrations VALUES($v,$t)"; cmd.Parameters.AddWithValue("$v", v);
            cmd.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToString("o")); cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }
    public int SchemaVersion() { using var c = Open(); return Convert.ToInt32(Scalar(c, "SELECT COALESCE(MAX(Version),0) FROM SchemaMigrations")); }

    public void SaveResult(Question q, string fingerprint, AnswerResult a, string provider, string model, long latencyMs, string status = "ok")
    {
        using var c = Open(); using var tx = c.BeginTransaction();
        string qid = q.Id;
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT Id FROM Questions WHERE Fingerprint=$f"; cmd.Parameters.AddWithValue("$f", fingerprint);
            if (cmd.ExecuteScalar() is string existing) qid = existing;
            else
            {
                cmd.CommandText = "INSERT INTO Questions VALUES($id,$f,$s,$o,$t,$u,$m,$c,$at)";
                cmd.Parameters.AddWithValue("$id", q.Id); cmd.Parameters.AddWithValue("$s", q.Stem);
                cmd.Parameters.AddWithValue("$o", System.Text.Json.JsonSerializer.Serialize(q.Options));
                cmd.Parameters.AddWithValue("$t", q.Type.ToString()); cmd.Parameters.AddWithValue("$u", (object?)q.SourceUrl ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$m", q.CaptureMethod); cmd.Parameters.AddWithValue("$c", q.Confidence);
                cmd.Parameters.AddWithValue("$at", q.CreatedAt.ToString("o")); cmd.ExecuteNonQuery();
            }
        }
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO Answers VALUES($id,$q,$p,$m,$a,$e,$k,$n,$pt,$ct,$tt,$l,$st,$at)";
            cmd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString()); cmd.Parameters.AddWithValue("$q", qid);
            cmd.Parameters.AddWithValue("$p", provider); cmd.Parameters.AddWithValue("$m", model);
            cmd.Parameters.AddWithValue("$a", a.Answer); cmd.Parameters.AddWithValue("$e", a.Explanation);
            cmd.Parameters.AddWithValue("$k", System.Text.Json.JsonSerializer.Serialize(a.KnowledgePoints));
            cmd.Parameters.AddWithValue("$n", a.ConfidenceNote);
            cmd.Parameters.AddWithValue("$pt", (object?)a.Usage?.PromptTokens ?? DBNull.Value);   // 无 usage 则存 NULL
            cmd.Parameters.AddWithValue("$ct", (object?)a.Usage?.CompletionTokens ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$tt", (object?)a.Usage?.TotalTokens ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$l", latencyMs); cmd.Parameters.AddWithValue("$st", status);
            cmd.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("o")); cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public AnswerResult? FindCachedAnswer(string fingerprint)
    {
        using var c = Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = @"SELECT a.AnswerText,a.Explanation,a.KnowledgePoints,a.ConfidenceNote FROM Answers a JOIN Questions q ON q.Id=a.QuestionId
                            WHERE q.Fingerprint=$f AND a.Status='ok' ORDER BY a.CreatedAt DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$f", fingerprint);
        using var r = cmd.ExecuteReader(); if (!r.Read()) return null;
        var kp = System.Text.Json.JsonSerializer.Deserialize<List<string>>(r.GetString(2)) ?? new();
        return new AnswerResult(r.GetString(0), r.GetString(1), kp, r.GetString(3));
    }

    public IReadOnlyList<string> AllFingerprints() { using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT Fingerprint FROM Questions"; using var r = cmd.ExecuteReader(); var l = new List<string>(); while (r.Read()) l.Add(r.GetString(0)); return l; }

    public IReadOnlyList<HistoryItem> History(int limit = 200)
    {
        using var c = Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = @"SELECT q.Id,q.Fingerprint,q.Stem,q.OptionsJson,a.AnswerText,a.Explanation,a.Status,a.LatencyMs,a.CreatedAt
                            FROM Answers a JOIN Questions q ON q.Id=a.QuestionId ORDER BY a.CreatedAt DESC LIMIT $n";
        cmd.Parameters.AddWithValue("$n", limit);
        using var r = cmd.ExecuteReader(); var l = new List<HistoryItem>();
        while (r.Read()) l.Add(new HistoryItem(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetInt64(7), DateTimeOffset.Parse(r.GetString(8))));
        return l;
    }

    public void SaveSetting(string k, string v) { using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "INSERT INTO Settings VALUES($k,$v) ON CONFLICT(Key) DO UPDATE SET Value=$v"; cmd.Parameters.AddWithValue("$k", k); cmd.Parameters.AddWithValue("$v", v); cmd.ExecuteNonQuery(); }
    public string? GetSetting(string k) { using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT Value FROM Settings WHERE Key=$k"; cmd.Parameters.AddWithValue("$k", k); return cmd.ExecuteScalar() as string; }

    /// <summary>保存提供商配置;只存 ApiKeySecretRef,绝不存明文 Key。</summary>
    public void SaveProvider(ProviderConfig p)
    {
        using var c = Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = @"INSERT OR REPLACE INTO Providers
            (Id,Name,BaseUrl,ModelId,IsDefault,TimeoutSeconds,SupportsStreaming,ApiKeySecretRef,VisionModelId,SystemPrompt,CaptureMode,UpscaleLowResImages)
            VALUES($id,$n,$u,$m,$d,$t,$s,$r,$vm,$sp,$cm,$up)";
        cmd.Parameters.AddWithValue("$id", p.Id); cmd.Parameters.AddWithValue("$n", p.Name); cmd.Parameters.AddWithValue("$u", p.BaseUrl);
        cmd.Parameters.AddWithValue("$m", p.ModelId); cmd.Parameters.AddWithValue("$d", p.IsDefault ? 1 : 0);
        cmd.Parameters.AddWithValue("$t", p.TimeoutSeconds); cmd.Parameters.AddWithValue("$s", p.SupportsStreaming ? 1 : 0);
        cmd.Parameters.AddWithValue("$r", "provider:" + p.Id);
        cmd.Parameters.AddWithValue("$vm", p.VisionModelId ?? "");
        cmd.Parameters.AddWithValue("$sp", p.SystemPrompt ?? "");
        cmd.Parameters.AddWithValue("$cm", p.CaptureMode.ToString());
        cmd.Parameters.AddWithValue("$up", p.UpscaleLowResImages ? 1 : 0);
        cmd.ExecuteNonQuery();
    }
    public IReadOnlyList<ProviderConfig> Providers()
    {
        using var c = Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT Id,Name,BaseUrl,ModelId,IsDefault,TimeoutSeconds,SupportsStreaming,VisionModelId,SystemPrompt,CaptureMode,UpscaleLowResImages FROM Providers";
        using var r = cmd.ExecuteReader(); var l = new List<ProviderConfig>();
        while (r.Read())
        {
            var cmRaw = r.IsDBNull(9) ? "VisionDirect" : r.GetString(9);
            var cm = Enum.TryParse<CaptureMode>(cmRaw, true, out var parsedCm) ? parsedCm : CaptureMode.VisionDirect;
            l.Add(new ProviderConfig
            {
                Id = r.GetString(0), Name = r.GetString(1), BaseUrl = r.GetString(2), ModelId = r.GetString(3),
                IsDefault = r.GetInt32(4) == 1, TimeoutSeconds = r.GetInt32(5), SupportsStreaming = r.GetInt32(6) == 1,
                VisionModelId = r.IsDBNull(7) ? "" : r.GetString(7),
                SystemPrompt = r.IsDBNull(8) ? "" : r.GetString(8),
                CaptureMode = cm,
                UpscaleLowResImages = r.IsDBNull(10) || r.GetInt32(10) == 1
            });
        }
        return l;
    }

    public void Log(string level, string message) { using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "INSERT INTO RequestLogs(At,Level,Message) VALUES($a,$l,$m)"; cmd.Parameters.AddWithValue("$a", DateTimeOffset.UtcNow.ToString("o")); cmd.Parameters.AddWithValue("$l", level); cmd.Parameters.AddWithValue("$m", LogSanitizer.Redact(message)); cmd.ExecuteNonQuery(); }
    public IReadOnlyList<string> RecentLogs(int n = 200) { using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT At||' ['||Level||'] '||Message FROM RequestLogs ORDER BY Id DESC LIMIT $n"; cmd.Parameters.AddWithValue("$n", n); using var r = cmd.ExecuteReader(); var l = new List<string>(); while (r.Read()) l.Add(r.GetString(0)); return l; }

    public void DeleteAllHistory() { using var c = Open(); Exec(c, "DELETE FROM Answers; DELETE FROM Questions; DELETE FROM RequestLogs;"); }
    public void DeleteQuestion(string fingerprint) { using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "DELETE FROM Questions WHERE Fingerprint=$f"; cmd.Parameters.AddWithValue("$f", fingerprint); cmd.ExecuteNonQuery(); }
    public string ExportJson() => System.Text.Json.JsonSerializer.Serialize(History(100000), new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    static void Exec(SqliteConnection c, string sql) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
    static object? Scalar(SqliteConnection c, string sql) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; return cmd.ExecuteScalar(); }
    public void Dispose() { _keep?.Dispose(); SqliteConnection.ClearAllPools(); }
}
