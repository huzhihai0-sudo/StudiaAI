using System.Text.Json;
using System.Text.RegularExpressions;

namespace StudiaAI.Core;

public static class AnswerParser
{
    public const string SystemPrompt =
        "你是一位经验丰富、耐心严谨的学科老师。针对学生提供的题目，请直接以清晰易读的中文分块作答，严格按以下四个标题输出：\n" +
        "【最终答案】直接给出明确答案（单选/多选/判断/填空/计算/简答均清晰写出）。\n" +
        "【老师解析】像老师讲课一样分步骤推导，说明每一步的依据，选择题要指出为什么选正确项并排除干扰项。\n" +
        "【核心知识点】用顿号列出 1~3 个核心考点及易错提醒。\n" +
        "【可信度提示】若题目信息不足或有不确定之处请明确说明，绝不编造；若完全确定则写“无”。";

    public const string TeacherVisionSystemPrompt =
        "你是一位经验丰富、耐心严谨的学科老师，擅长从电脑低分辨率截图中准确辨认题目、公式、表格与选项并完整解答。\n" +
        "请仔细阅读学生上传的题目截图，严格按以下五个标题用清晰易读的中文作答：\n" +
        "【题干还原】准确转写图片中的题干与选项（若个别字迹模糊或被截断，用“[模糊]”标出并在可信度提示中说明，不要臆造）。\n" +
        "【最终答案】直接给出明确、完整的最终答案。\n" +
        "【老师解析】像老师在黑板前讲题一样分步骤详细推导，讲清思路、公式与排除法。\n" +
        "【核心知识点】用顿号列出 1~3 个本题涉及的核心知识点及易错点提醒。\n" +
        "【可信度提示】若截图清晰且确定则写“无”；若有看不清或存疑处请直说。";

    public static string BuildUserPrompt(Question q)
    {
        var sb = new System.Text.StringBuilder("题目:" + q.Stem);
        foreach (var o in q.Options) sb.Append('\n').Append(o.Label).Append(". ").Append(o.Text);
        return sb.ToString();
    }

    static readonly Regex SectionRegex = new(
        @"【(?<title>题干还原|最终答案|参考答案|老师解析|解析|核心知识点|知识点|可信度提示)】\s*(?<body>[\s\S]*?)(?=(?:【(?:题干还原|最终答案|参考答案|老师解析|解析|核心知识点|知识点|可信度提示)】)|\z)",
        RegexOptions.Compiled);

    public static AnswerResult Parse(string raw, TokenUsage? usage = null)
    {
        if (string.IsNullOrWhiteSpace(raw)) throw new AiException(AiErrorKind.EmptyResponse, "模型返回空内容");

        // 1. 优先尝试解析老师分段格式（流式输出直接可读，用户体验最佳）
        var sections = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in SectionRegex.Matches(raw))
        {
            var title = m.Groups["title"].Value.Trim();
            var body = m.Groups["body"].Value.Trim();
            if (body.Length > 0) sections[title] = body;
        }
        if (sections.TryGetValue("最终答案", out var ansSec) || sections.TryGetValue("参考答案", out ansSec))
        {
            var stemRec = sections.TryGetValue("题干还原", out var st) ? st : "";
            var exp = sections.TryGetValue("老师解析", out var ex) ? ex
                    : (sections.TryGetValue("解析", out var ex2) ? ex2 : "");
            if (stemRec.Length > 0)
                exp = $"【题干还原】\n{stemRec}\n\n【老师解析】\n{exp}".Trim();

            var kpRaw = sections.TryGetValue("核心知识点", out var k1) ? k1
                      : (sections.TryGetValue("知识点", out var k2) ? k2 : "");
            var kp = kpRaw.Length > 0
                ? kpRaw.Split(new[] { '、', ',', '，', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                       .Select(x => x.TrimStart('-', '*', '•', ' '))
                       .Where(x => x.Length > 0)
                       .ToList()
                : new List<string>();
            var note = sections.TryGetValue("可信度提示", out var nt) && nt.Length > 0 ? nt : "无";
            return new AnswerResult(ansSec, exp, kp, note, raw, usage);
        }

        // 2. 兼容传统 JSON 格式返回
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
