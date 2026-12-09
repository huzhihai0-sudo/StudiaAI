using System.Net;
using System.Text;
using System.Text.Json;
using StudiaAI.AI;
using StudiaAI.Core;
using StudiaAI.Storage;
using Xunit;

namespace StudiaAI.Tests;

public sealed class VisionTests
{
    static readonly byte[] SamplePngA = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a8b8AAAAASUVORK5CYII=");
    static readonly byte[] SamplePngB = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    [Fact]
    public void ImageQuestions_HaveDistinctFingerprints_WhenImagesDiffer()
    {
        var q1 = new Question("[截图识图]", Array.Empty<QuestionOption>(), CaptureMethod: "vision", ImageBytes: SamplePngA);
        var q2 = new Question("[截图识图]", Array.Empty<QuestionOption>(), CaptureMethod: "vision", ImageBytes: SamplePngB);
        var q1Copy = new Question("[截图识图]", Array.Empty<QuestionOption>(), CaptureMethod: "vision", ImageBytes: SamplePngA);

        var fp1 = QuestionNormalizer.Fingerprint(q1);
        var fp2 = QuestionNormalizer.Fingerprint(q2);
        var fp1Copy = QuestionNormalizer.Fingerprint(q1Copy);

        Assert.Equal(fp1, fp1Copy);
        Assert.NotEqual(fp1, fp2);
    }

    [Fact]
    public void AnswerParser_ParsesTeacherSegmentedResponse()
    {
        const string raw = """
            【题干还原】
            计算 2 + 3 × 4 的结果。
            【最终答案】
            14
            【老师解析】
            先算乘法 3 × 4 = 12，再算加法 2 + 12 = 14。
            【核心知识点】
            四则运算优先级、先乘除后加减
            【可信度提示】
            无
            """;

        var ans = AnswerParser.Parse(raw);
        Assert.Equal("14", ans.Answer);
        Assert.Contains("【题干还原】", ans.Explanation);
        Assert.Contains("3 × 4 = 12", ans.Explanation);
        Assert.Contains("四则运算优先级", ans.KnowledgePoints);
        Assert.Equal("无", ans.ConfidenceNote);
    }

    sealed class CaptureHandler : HttpMessageHandler
    {
        public string? LastBody { get; private set; }
        public Func<HttpRequestMessage, HttpResponseMessage> Responder { get; init; } = _ => new HttpResponseMessage(HttpStatusCode.OK);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content != null)
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken);
            return Responder(request);
        }
    }

    [Fact]
    public async Task OpenAiProvider_SendsMultimodalImageUrl_AndTeacherPrompt()
    {
        var handler = new CaptureHandler
        {
            Responder = _ =>
            {
                var sse = "data: {\"choices\":[{\"delta\":{\"content\":\"【最终答案】\\nB\"}}]}\n\n" +
                          "data: {\"choices\":[{\"delta\":{\"content\":\"\\n【老师解析】\\n因为 7 是质数。\"}}]}\n\n" +
                          "data: [DONE]\n\n";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(sse, Encoding.UTF8, "text/event-stream")
                };
            }
        };

        var cfg = new ProviderConfig
        {
            Name = "DeepSeek",
            BaseUrl = "https://api.deepseek.com/v1",
            ModelId = "deepseek-chat",
            VisionModelId = "deepseek-flash",
            ApiKey = "sk-test",
            SupportsStreaming = true
        };

        var provider = new OpenAiCompatibleProvider(cfg, new HttpClient(handler));
        var q = new Question("[截图识图]", Array.Empty<QuestionOption>(), CaptureMethod: "vision", ImageBytes: SamplePngA);

        var sb = new StringBuilder();
        await foreach (var chunk in provider.StreamAsync(q, default))
            sb.Append(chunk.Delta);

        Assert.Contains("【最终答案】", sb.ToString());
        Assert.NotNull(handler.LastBody);

        using var doc = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("deepseek-flash", doc.RootElement.GetProperty("model").GetString());
        var msgs = doc.RootElement.GetProperty("messages");
        Assert.Contains("学科老师", msgs[0].GetProperty("content").GetString());

        var userContent = msgs[1].GetProperty("content");
        Assert.Equal(JsonValueKind.Array, userContent.ValueKind);
        var imgUrl = userContent[1].GetProperty("image_url").GetProperty("url").GetString();
        Assert.StartsWith("data:image/png;base64,", imgUrl);
    }

    [Fact]
    public async Task OpenAiProvider_TestVisionConnection_SendsImageUrl()
    {
        var handler = new CaptureHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"OK\"}}]}", Encoding.UTF8, "application/json")
            }
        };

        var cfg = new ProviderConfig
        {
            Name = "DeepSeek",
            BaseUrl = "https://api.deepseek.com/v1",
            ModelId = "deepseek-flash",
            ApiKey = "sk-test"
        };

        var provider = new OpenAiCompatibleProvider(cfg, new HttpClient(handler));
        var reply = await provider.TestVisionConnectionAsync(default);

        Assert.Equal("OK", reply);
        Assert.Contains("image_url", handler.LastBody);
    }

    [Fact]
    public void Database_V2Migration_PersistsVisionProviderFields()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"studia-v2-{Guid.NewGuid():N}.db");
        try
        {
            using var db = new Database(tempDb);
            db.Migrate();
            Assert.Equal(2, db.SchemaVersion());

            var cfg = new ProviderConfig
            {
                Id = "ds-1",
                Name = "DeepSeek 视觉老师",
                BaseUrl = "https://api.deepseek.com/v1",
                ModelId = "deepseek-flash",
                VisionModelId = "deepseek-v4-pro",
                SystemPrompt = "自定义数学老师提示词",
                CaptureMode = CaptureMode.VisionDirect,
                UpscaleLowResImages = true,
                IsDefault = true
            };
            db.SaveProvider(cfg);

            var loaded = Assert.Single(db.Providers());
            Assert.Equal("deepseek-v4-pro", loaded.VisionModelId);
            Assert.Equal("自定义数学老师提示词", loaded.SystemPrompt);
            Assert.Equal(CaptureMode.VisionDirect, loaded.CaptureMode);
            Assert.True(loaded.UpscaleLowResImages);
        }
        finally
        {
            if (File.Exists(tempDb)) File.Delete(tempDb);
        }
    }
}
