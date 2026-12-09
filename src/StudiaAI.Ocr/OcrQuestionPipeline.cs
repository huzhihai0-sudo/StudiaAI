using System.Diagnostics;
using StudiaAI.Core;

namespace StudiaAI.Ocr;

public sealed record OcrPipelineResult(
    Question? Question,
    string RawText,
    double OcrConfidence,
    double CombinedConfidence,
    bool NeedsUserReview,
    string DiagnosticNote,
    string TempFilePathForAudit);

/// <summary>
/// 授权屏幕捕获 → 临时文件（用完即删）→ OCR → 题目结构化与置信度评估。
/// </summary>
public sealed class OcrQuestionPipeline
{
    readonly IScreenCapture _capture;
    readonly IOcrProvider _ocr;
    readonly string _tempDir;
    public double MinAutoSubmitConfidence { get; init; } = 0.55;

    public OcrQuestionPipeline(IScreenCapture capture, IOcrProvider ocr, string tempDir)
    {
        _capture = capture;
        _ocr = ocr;
        _tempDir = tempDir;
    }

    public async Task<OcrPipelineResult> CaptureAndRecognizeAsync(CancellationToken ct = default)
    {
        // 1. 仅在用户明确触发时捕获；受保护或权限被拒会直接抛出 CaptureDeniedException，不绕过
        var png = await _capture.CaptureRegionAsync(ct);
        if (!ScreenFrameAnalyzer.IsValidPng(png))
            throw new CaptureDeniedException("屏幕捕获未返回有效图像，可能受到系统或窗口保护。");

        // 2. 写入临时文件，任务结束或异常时自动删除
        using var scope = TempScreenshotScope.Create(_tempDir, png);

        // 3. 调用可插拔 OCR Provider
        var ocrResult = await _ocr.RecognizeAsync(png, ct);
        return StructureAndScore(ocrResult, scope.FilePath);
    }

    /// <summary>纯逻辑：对 OCR 结果做题目结构化与置信度评估。</summary>
    public OcrPipelineResult StructureAndScore(OcrResult ocrResult, string auditPath = "")
    {
        var raw = (ocrResult.Text ?? "").Trim();
        var ocrConf = Math.Clamp(ocrResult.Confidence, 0.0, 1.0);
        if (raw.Length == 0)
            return new OcrPipelineResult(null, "", ocrConf, 0, true, "OCR 未识别到文字，请确认选区清晰或改用手动输入。", auditPath);

        var parsed = QuestionParser.Parse(raw, method: "ocr");
        if (parsed != null)
        {
            double combined = Math.Round(Math.Clamp(ocrConf * 0.6 + parsed.Confidence * 0.4, 0, 1), 3);
            var q = parsed with { Confidence = combined };
            bool review = combined < MinAutoSubmitConfidence;
            string note = review
                ? $"OCR 置信度偏低({combined:P0})，建议核对文字后再分析。"
                : $"已识别题目({q.Options.Count}个选项，综合置信度 {combined:P0})。";
            return new OcrPipelineResult(q, raw, ocrConf, combined, review, note, auditPath);
        }

        // 未命中选择题/关键词规则，但有一定文本量：作为低置信度简答题返回并要求用户核对
        if (raw.Length >= 6)
        {
            double combined = Math.Round(Math.Min(0.45, ocrConf * 0.5), 3);
            var q = new Question(raw, Array.Empty<QuestionOption>(), QuestionType.ShortAnswer, null, "ocr", combined);
            return new OcrPipelineResult(q, raw, ocrConf, combined, true,
                $"未能识别出明确题干/选项结构（综合置信度 {combined:P0}），请核对后再分析。", auditPath);
        }

        return new OcrPipelineResult(null, raw, ocrConf, 0, true, "识别文字过短，无法构成有效题目。", auditPath);
    }
}

/// <summary>用于测试的 Mock OCR Provider。</summary>
public sealed class MockOcrProvider : IOcrProvider
{
    public string Name => "MockOCR";
    public Func<byte[], OcrResult> Handler { get; set; } = _ => new("1. 下列哪个是质数?\nA. 4\nB. 7\nC. 9", 0.92);
    public Task<OcrResult> RecognizeAsync(byte[] png, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Handler(png));
    }
}

/// <summary>
/// 可选外部命令行 OCR Provider（例如用户在 models/ 中自行放置的 PaddleOCR / RapidOCR / Tesseract 包装脚本）。
/// 约定：参数为临时 PNG 路径，标准输出为识别文本；临时文件用完自动删除。
/// </summary>
public sealed class ExternalCommandOcrProvider : IOcrProvider
{
    readonly string _executable;
    readonly string _argumentsTemplate;
    readonly string _tempDir;
    readonly TimeSpan _timeout;
    public string Name { get; }

    public ExternalCommandOcrProvider(string name, string executable, string argumentsTemplate, string tempDir, TimeSpan? timeout = null)
    {
        Name = name;
        _executable = executable;
        _argumentsTemplate = argumentsTemplate;
        _tempDir = tempDir;
        _timeout = timeout ?? TimeSpan.FromSeconds(30);
    }

    public async Task<OcrResult> RecognizeAsync(byte[] png, CancellationToken ct)
    {
        using var scope = TempScreenshotScope.Create(_tempDir, png);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(_timeout);

        var psi = new ProcessStartInfo
        {
            FileName = _executable,
            Arguments = _argumentsTemplate.Replace("{image}", $"\"{scope.FilePath}\""),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.Environment["PYTHONUTF8"] = "1";
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"无法启动外部 OCR 进程: {_executable}");
        var stdoutTask = p.StandardOutput.ReadToEndAsync(linked.Token);
        var stderrTask = p.StandardError.ReadToEndAsync(linked.Token);
        await p.WaitForExitAsync(linked.Token);
        var text = (await stdoutTask).Trim();
        var err = (await stderrTask).Trim();
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"外部 OCR({Name}) 退出码 {p.ExitCode}: {err}");
        return new OcrResult(text, text.Length > 0 ? 0.85 : 0.0);
    }
}
