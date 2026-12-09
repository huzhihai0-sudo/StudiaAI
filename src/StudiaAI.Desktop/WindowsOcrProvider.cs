using System.IO;
using StudiaAI.Core;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace StudiaAI.Desktop;

/// <summary>
/// 基于 Windows 10/11 内置 WinRT OcrEngine 的本地 OCR Provider。
/// 零额外体积、离线运行、无第三方许可证风险；依赖系统已安装的 OCR 语言包（优先 zh-Hans-CN）。
/// </summary>
public sealed class WindowsOcrProvider : IOcrProvider
{
    public string Name => "Windows OCR";

    public async Task<StudiaAI.Core.OcrResult> RecognizeAsync(byte[] png, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var engine = CreateEngine();

        using var mem = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(mem.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(png);
            await writer.StoreAsync().AsTask(ct);
            writer.DetachStream();
        }
        mem.Seek(0);

        var decoder = await BitmapDecoder.CreateAsync(mem).AsTask(ct);
        using var softwareBitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied).AsTask(ct);

        var result = await engine.RecognizeAsync(softwareBitmap).AsTask(ct);
        var lines = result.Lines.Select(l => l.Text.Trim()).Where(t => t.Length > 0).ToList();
        var text = string.Join("\n", lines);

        // Windows OcrEngine 不直接返回逐词置信度；依据识别行数与非空白字符比例给出保守估计
        double conf = EstimateConfidence(text, lines.Count);
        return new StudiaAI.Core.OcrResult(text, conf);
    }

    static OcrEngine CreateEngine()
    {
        var zh = new Language("zh-Hans-CN");
        if (OcrEngine.IsLanguageSupported(zh))
        {
            var e = OcrEngine.TryCreateFromLanguage(zh);
            if (e != null) return e;
        }
        var fallback = OcrEngine.TryCreateFromUserProfileLanguages();
        if (fallback != null) return fallback;

        throw new InvalidOperationException(
            "当前 Windows 系统未安装可用的 OCR 语言包。请在“设置 → 时间和语言 → 语言”中安装“中文(简体)”语言包，或改用手动输入。");
    }

    static double EstimateConfidence(string text, int lineCount)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0.0;
        int valid = text.Count(c => char.IsLetterOrDigit(c) || c >= 0x4E00 && c <= 0x9FFF);
        double ratio = (double)valid / Math.Max(1, text.Length);
        return Math.Round(Math.Clamp(0.45 + ratio * 0.4 + Math.Min(lineCount, 4) * 0.025, 0.2, 0.92), 3);
    }
}
