using StudiaAI.Core;
using Xunit;
namespace StudiaAI.Tests;

public class CoreTests
{
    static Question Q(string s, params string[] o) => new(s, o.Select((t, i) => new QuestionOption(((char)('A' + i)).ToString(), t)).ToList());

    [Fact] public void SameText_SameFingerprint() =>
        Assert.Equal(QuestionNormalizer.Fingerprint(Q("1. 下列哪个是质数?", "4", "7")), QuestionNormalizer.Fingerprint(Q("  第2题:下列哪个是质数?? ", "4", "7")));
    [Fact] public void OptionOrder_DoesNotChangeFingerprint() =>
        Assert.Equal(QuestionNormalizer.Fingerprint(Q("x是什么", "苹果", "香蕉")), QuestionNormalizer.Fingerprint(Q("x是什么", "香蕉", "苹果")));
    [Fact] public void DifferentQuestions_DifferentFingerprint() =>
        Assert.NotEqual(QuestionNormalizer.Fingerprint(Q("2+2等于几", "3", "4")), QuestionNormalizer.Fingerprint(Q("2+3等于几", "3", "4")));
    [Fact] public void DifferentOptions_DifferentFingerprint() =>
        Assert.NotEqual(QuestionNormalizer.Fingerprint(Q("同一题干", "甲", "乙")), QuestionNormalizer.Fingerprint(Q("同一题干", "甲", "丙")));
    [Fact] public void FullWidth_Normalized() =>
        Assert.Equal(QuestionNormalizer.NormalizeText("ＡＢＣ　１２３"), QuestionNormalizer.NormalizeText("abc 123"));
    [Fact] public void Fingerprint_IsSha256Hex() => Assert.Matches("^[0-9a-f]{64}$", QuestionNormalizer.Fingerprint(Q("a", "b", "c")));

    [Fact] public void Gate_DedupesAndForce()
    {
        var g = new QuestionGate(); var q = Q("题", "a", "b");
        Assert.True(g.TryAccept(q, false, out _)); Assert.False(g.TryAccept(q, false, out _)); Assert.True(g.TryAccept(q, true, out _));
    }

    [Fact] public async Task Debouncer_OnlyLastRuns()
    {
        using var d = new Debouncer(TimeSpan.FromMilliseconds(300)); int n = 0, last = 0;
        for (int i = 1; i <= 5; i++) { int v = i; d.Trigger(() => { Interlocked.Increment(ref n); last = v; return Task.CompletedTask; }); }
        await Task.Delay(900); Assert.Equal(1, n); Assert.Equal(5, last);
    }

    [Fact] public void Parser_ChoiceQuestion()
    {
        var q = QuestionParser.Parse("1. 下列哪个是质数?\nA. 4\nB. 7\nC. 9\nD. 15")!;
        Assert.Equal(4, q.Options.Count); Assert.Equal("B", q.Options[1].Label); Assert.Equal("7", q.Options[1].Text);
    }
    [Fact] public void Parser_RejectsNonQuestion() => Assert.Null(QuestionParser.Parse("今天天气不错"));

    [Fact] public void AnswerParser_Structured()
    {
        var a = AnswerParser.Parse("```json\n{\"answer\":\"B\",\"explanation\":\"7是质数\",\"knowledge_points\":[\"质数\"],\"confidence_note\":\"无\"}\n```");
        Assert.Equal("B", a.Answer); Assert.Single(a.KnowledgePoints);
    }
    [Fact] public void AnswerParser_Unstructured_FlagsUncertainty()
    {
        var a = AnswerParser.Parse("我觉得是B"); Assert.Equal("我觉得是B", a.Answer); Assert.Contains("未按结构化", a.ConfidenceNote);
    }
    [Fact] public void AnswerParser_Empty_Throws() => Assert.Equal(AiErrorKind.EmptyResponse, Assert.Throws<AiException>(() => AnswerParser.Parse("  ")).Kind);

    [Fact] public void Question_JsonRoundTrip()
    {
        var q = Q("题干", "a", "b"); var j = System.Text.Json.JsonSerializer.Serialize(q);
        var r = System.Text.Json.JsonSerializer.Deserialize<Question>(j)!;
        Assert.Equal(q.Stem, r.Stem); Assert.Equal(2, r.Options.Count);
    }

    [Fact] public void Redact_HidesKeys() { var s = LogSanitizer.Redact("Authorization: Bearer sk-abcdef123456789 key"); Assert.DoesNotContain("abcdef123456789", s); }
}

public class SecretStoreTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "studia_t_" + Guid.NewGuid().ToString("N"));
    public SecretStoreTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact] public void RoundTrip_AcrossInstances()
    {
        var p = Path.Combine(_dir, "s.json");
        var a = new PasswordSecretStore(p); a.Unlock("pw 中文"); a.Set("k", "sk-secret-123");
        var b = new PasswordSecretStore(p); b.Unlock("pw 中文"); Assert.Equal("sk-secret-123", b.Get("k"));
    }
    [Fact] public void WrongPassword_Rejected()
    {
        var p = Path.Combine(_dir, "s.json"); new PasswordSecretStore(p).Unlock("right");
        Assert.Throws<UnauthorizedAccessException>(() => new PasswordSecretStore(p).Unlock("wrong"));
    }
    [Fact] public void FileHasNoPlaintext()
    {
        var p = Path.Combine(_dir, "s.json"); var s = new PasswordSecretStore(p); s.Unlock("pw"); s.Set("k", "sk-PLAINTEXT-MARKER");
        Assert.DoesNotContain("PLAINTEXT-MARKER", File.ReadAllText(p));
    }
    [Fact] public void Locked_Throws() { var s = new PasswordSecretStore(Path.Combine(_dir, "s.json")); Assert.Throws<InvalidOperationException>(() => s.Get("k")); }
    [Fact] public void Tampered_Rejected()
    {
        var p = Path.Combine(_dir, "s.json"); var s = new PasswordSecretStore(p); s.Unlock("pw"); s.Set("k", "v");
        var j = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(p))!; var items = j["Items"]!.AsObject();
        var raw = Convert.FromBase64String(items["k"]!.GetValue<string>()); raw[^1] ^= 1; items["k"] = Convert.ToBase64String(raw);
        File.WriteAllText(p, j.ToJsonString());
        var b = new PasswordSecretStore(p); b.Unlock("pw"); Assert.Throws<System.Security.Cryptography.AuthenticationTagMismatchException>(() => b.Get("k"));
    }
}

public class NormalizerRegressionTests
{
    [Fact] public void LeadingDigitInStem_NotTreatedAsQuestionNumber() =>
        Assert.NotEqual(QuestionNormalizer.NormalizeText("2+2等于几"), QuestionNormalizer.NormalizeText("+2等于几"));
    [Theory] [InlineData("1. 题干")] [InlineData("第12题 题干")] [InlineData("3、题干")] [InlineData("(4) 题干")]
    public void RealNumbering_Stripped(string s) => Assert.Equal("题干", QuestionNormalizer.NormalizeText(s));
}
