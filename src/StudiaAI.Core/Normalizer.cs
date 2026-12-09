using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace StudiaAI.Core;

public static class QuestionNormalizer
{
    static readonly Regex Ws = new(@"\s+", RegexOptions.Compiled);
    static readonly Regex Punct = new(@"[\p{P}\p{S}]+", RegexOptions.Compiled);
    static readonly Regex Number = new(@"^\s*([\(（]?第\s*\d+\s*题|[\(（]?\d+\s*[\.、\)）:：])\s*", RegexOptions.Compiled);

    /// <summary>规范化:全角→半角、小写、去题号、去空白与标点。</summary>
    public static string NormalizeText(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        s = s.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        s = Number.Replace(s, "");
        s = Punct.Replace(s, "");
        return Ws.Replace(s, "");
    }

    /// <summary>指纹 = SHA-256(规范化题干 + 排序后的规范化选项文本)；带图题目按图片 SHA-256 + 补充文本计算指纹。</summary>
    public static string Fingerprint(Question q)
    {
        if (q.HasImage)
        {
            var imgHash = Convert.ToHexString(SHA256.HashData(q.ImageBytes!)).ToLowerInvariant();
            var stemNorm = NormalizeText(q.Stem);
            var imgBytes = Encoding.UTF8.GetBytes($"img:{imgHash}\u001f{stemNorm}");
            return Convert.ToHexString(SHA256.HashData(imgBytes)).ToLowerInvariant();
        }
        var parts = new List<string> { NormalizeText(q.Stem) };
        parts.AddRange(q.Options.Select(o => NormalizeText(o.Text)).OrderBy(x => x, StringComparer.Ordinal));
        var bytes = Encoding.UTF8.GetBytes(string.Join("\u001f", parts));
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}

/// <summary>从纯文本(OCR/手动粘贴)解析题干与选项。</summary>
public static class QuestionParser
{
    static readonly Regex Opt = new(@"^\s*[\(（]?([A-Ha-h])[\)）\.\、．:：]\s*(.*)$", RegexOptions.Compiled);
    static readonly Regex Key = new(@"(\?|？|下列|以下|选择|填空|判断|计算|求|解答|which|what|how|choose)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static Question? Parse(string text, string method = "manual", string? url = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var stem = new StringBuilder(); var opts = new List<(string L, StringBuilder T)>();
        foreach (var raw in text.Split('\n'))
        {
            var ln = raw.Trim(); if (ln.Length == 0) continue;
            var m = Opt.Match(ln);
            if (m.Success) opts.Add((m.Groups[1].Value.ToUpperInvariant(), new StringBuilder(m.Groups[2].Value)));
            else if (opts.Count > 0) opts[^1].T.Append(' ').Append(ln);
            else { if (stem.Length > 0) stem.Append(' '); stem.Append(ln); }
        }
        var s = stem.ToString();
        if (opts.Count < 2 && !(s.Length >= 8 && Key.IsMatch(s))) return null;
        var type = opts.Count >= 2 ? QuestionType.SingleChoice : QuestionType.ShortAnswer;
        return new Question(s, opts.Select(o => new QuestionOption(o.L, o.T.ToString())).ToList(), type, url, method,
            opts.Count >= 2 ? 0.9 : 0.6);
    }
}
