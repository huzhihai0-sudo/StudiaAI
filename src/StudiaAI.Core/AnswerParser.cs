using System.Text.Json;
using System.Text.RegularExpressions;

namespace StudiaAI.Core;

public static class AnswerParser
{
    public const string SystemPrompt =
        "你是学习辅导助手。针对给定题目,只输出一个JSON对象,字段:answer(参考答案),explanation(逐步解释)," +
        "knowledge_points(字符串数组),confidence_note(不确定或需核对之处;确定则写\"无\")。" +
        "若题目信息不足或你不确定,必须在confidence_note中明确说明,不要编造。";

    public static string BuildUserPrompt(Question q)
    {
        var sb = new System.Text.StringBuilder("题目:" + q.Stem);
        foreach (var o in q.Options) sb.Append('\n').Append(o.Label).Append(". ").Append(o.Text);
        return sb.ToString();
    }

    public static AnswerResult Parse(string raw, TokenUsage? usage = null)
    {
        if (string.IsNullOrWhiteSpace(raw)) throw new AiException(AiErrorKind.EmptyResponse, "模型返回空内容");
        var json = Regex.Match(raw, @"\{[\s\S]*\}").Value;
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            string S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            var kp = r.TryGetProperty("knowledge_points", out var k) && k.ValueKind == JsonValueKind.Array
                ? k.EnumerateArray().Select(x => x.ToString()).ToList() : new List<string>();
            var a = S("answer");
            if (a.Length == 0) throw new JsonException("no answer");
            var note = S("confidence_note");
            return new AnswerResult(a, S("explanation"), kp, note.Length == 0 ? "未提供" : note, raw, usage);
        }
        catch (JsonException)
        {   // 格式不合规:原文展示,并明确标注未结构化
            return new AnswerResult(raw.Trim(), "", Array.Empty<string>(), "模型未按结构化格式返回,以上为原文,请自行核对。", raw, usage);
        }
    }
}
