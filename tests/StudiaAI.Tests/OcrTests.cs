using StudiaAI.Core;
using StudiaAI.Ocr;
using Xunit;

namespace StudiaAI.Tests;

public class OcrTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "studia_ocr_" + Guid.NewGuid().ToString("N"));
    // 最小合法 PNG 头+占位字节（供魔数与临时文件测试）
    static readonly byte[] ValidPng = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 73, 72, 68, 82, 0, 0, 0, 1 };

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    sealed class StubCapture(Func<CancellationToken, Task<byte[]>> fn) : IScreenCapture
    {
        public Task<byte[]> CaptureRegionAsync(CancellationToken ct) => fn(ct);
    }

    [Fact]
    public void TempScreenshot_DeletedAfterDispose()
    {
        string path;
        using (var s = TempScreenshotScope.Create(_dir, ValidPng))
        {
            path = s.FilePath;
            Assert.True(File.Exists(path));
        }
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void FrameAnalyzer_DetectsProtectedBlackFrame()
    {
        var black = new byte[100 * 100 * 4];
        Assert.True(ScreenFrameAnalyzer.IsLikelyProtectedBlackFrame(black, 100, 100));

        var normal = new byte[100 * 100 * 4];
        Array.Fill(normal, (byte)200);
        Assert.False(ScreenFrameAnalyzer.IsLikelyProtectedBlackFrame(normal, 100, 100));
    }

    [Fact]
    public void FrameAnalyzer_ValidatesPngSignature()
    {
        Assert.True(ScreenFrameAnalyzer.IsValidPng(ValidPng));
        Assert.False(ScreenFrameAnalyzer.IsValidPng(new byte[] { 1, 2, 3, 4 }));
    }

    [Fact]
    public async Task Pipeline_Succeeds_AndDeletesTempFile()
    {
        var cap = new StubCapture(_ => Task.FromResult(ValidPng));
        var ocr = new MockOcrProvider();
        var pipe = new OcrQuestionPipeline(cap, ocr, _dir);

        var res = await pipe.CaptureAndRecognizeAsync();
        Assert.NotNull(res.Question);
        Assert.Equal("ocr", res.Question!.CaptureMethod);
        Assert.Equal(3, res.Question.Options.Count);
        Assert.False(res.NeedsUserReview);
        Assert.True(res.CombinedConfidence >= 0.7);
        // 关键：临时截图文件必须已删除
        Assert.False(File.Exists(res.TempFilePathForAudit));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Pipeline_ProtectedDenied_PropagatesWithoutBypass()
    {
        var cap = new StubCapture(_ => throw new CaptureDeniedException("受保护窗口拒绝捕获"));
        var pipe = new OcrQuestionPipeline(cap, new MockOcrProvider(), _dir);

        var ex = await Assert.ThrowsAsync<CaptureDeniedException>(() => pipe.CaptureAndRecognizeAsync());
        Assert.Contains("拒绝", ex.Message);
    }

    [Fact]
    public async Task Pipeline_OcrThrows_StillDeletesTempFile()
    {
        var cap = new StubCapture(_ => Task.FromResult(ValidPng));
        var ocr = new MockOcrProvider { Handler = _ => throw new InvalidOperationException("ocr boom") };
        var pipe = new OcrQuestionPipeline(cap, ocr, _dir);

        await Assert.ThrowsAsync<InvalidOperationException>(() => pipe.CaptureAndRecognizeAsync());
        Assert.True(!Directory.Exists(_dir) || Directory.GetFiles(_dir).Length == 0);
    }

    [Fact]
    public async Task Pipeline_InvalidImage_ThrowsCaptureDenied()
    {
        var cap = new StubCapture(_ => Task.FromResult(new byte[] { 0, 1, 2, 3 }));
        var pipe = new OcrQuestionPipeline(cap, new MockOcrProvider(), _dir);

        await Assert.ThrowsAsync<CaptureDeniedException>(() => pipe.CaptureAndRecognizeAsync());
    }

    [Fact]
    public void StructureAndScore_LowConfidence_FlagsReview()
    {
        var pipe = new OcrQuestionPipeline(new StubCapture(_ => Task.FromResult(ValidPng)), new MockOcrProvider(), _dir);
        var res = pipe.StructureAndScore(new OcrResult("一段没有明确选项也没有问号的识别文本", 0.7));
        Assert.NotNull(res.Question);
        Assert.True(res.NeedsUserReview);
        Assert.True(res.CombinedConfidence <= 0.45);
    }

    [Fact]
    public void StructureAndScore_EmptyText_ReturnsNullQuestion()
    {
        var pipe = new OcrQuestionPipeline(new StubCapture(_ => Task.FromResult(ValidPng)), new MockOcrProvider(), _dir);
        var res = pipe.StructureAndScore(new OcrResult("   ", 0.0));
        Assert.Null(res.Question);
        Assert.True(res.NeedsUserReview);
    }

    [Fact]
    public async Task ExternalCommandOcr_ReadsStdout_AndCleansTempFile()
    {
        // 用跨平台 python3 模拟外部 OCR 脚本，验证调用与临时文件清理
        var ocr = new ExternalCommandOcrProvider("test-ext", "python3", "-c \"import sys,os; assert os.path.exists(sys.argv[1]); print('1. 外部OCR题?\\nA. 甲\\nB. 乙')\" {image}", _dir);
        var res = await ocr.RecognizeAsync(ValidPng, default);
        Assert.Contains("外部OCR题", res.Text);
        Assert.Empty(Directory.GetFiles(_dir));
    }
}
