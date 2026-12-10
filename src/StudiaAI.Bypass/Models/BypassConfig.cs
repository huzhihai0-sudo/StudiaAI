namespace StudiaAI.Bypass.Models;

using System.Text.Json;

public sealed record BypassConfig
{
    public string XueTongExePath { get; init; } = @"C:\Program Files\学习通\cxstudy.exe";
    public string XueTongAsarPath { get; init; } = @"C:\Program Files\学习通\resources\app.asar";
    public string FridaScriptPath { get; init; } = "frida_bypass.js";
    public string FridaExamScriptPath { get; init; } = "frida_bypass_exam.js";
    public string PreloadScriptPath { get; init; } = "preload_bypass.js";
    public string PreloadExamScriptPath { get; init; } = "preload_bypass_exam.js";
    public string OutputQuestionsPath { get; init; } = "data/questions.jsonl";
    public bool AutoExitFullscreen { get; init; } = true;
    public bool UseFrida { get; init; } = true;
    public bool UsePreload { get; init; } = true;
    public bool UseBinaryPatch { get; init; } = false;
    public int FridaAttachRetryMs { get; init; } = 2000;

    // === 考试模式增强 ===
    public bool ExamMode { get; init; } = false;
    public bool BlockDesktopCapture { get; init; } = true;
    public bool BlockClipboardMonitor { get; init; } = true;
    public bool BlockHeartbeat { get; init; } = true;
    public bool SpoofFingerprint { get; init; } = true;
    public bool AllowAiApiOnly { get; init; } = true;
    public string AllowedApiDomains { get; init; } = "api.deepseek.com,omniroute,openai,azure,localhost,127.0.0.1";
    public bool ProtectOwnWindows { get; init; } = true;
    public bool RestoreXueTongWindows { get; init; } = true;
    public int MonitorIntervalMs { get; init; } = 1000;
}

public sealed record QuestionPayload
{
    public string Type { get; init; } = "";
    public string Method { get; init; } = "";
    public JsonElement Params { get; init; }
    public JsonElement Result { get; init; }
    public JsonElement Question { get; init; }
    public string Channel { get; init; } = "";
    public JsonElement Data { get; init; }
    public long Timestamp { get; init; }
}

public sealed record ExamQuestion
{
    public string Id { get; init; } = "";
    public string Stem { get; init; } = "";
    public string[] Options { get; init; } = Array.Empty<string>();
    public int? CorrectIndex { get; init; }
    public string Type { get; init; } = "";
    public string Subject { get; init; } = "";
    public long Timestamp { get; init; }
    public string RawJson { get; init; } = "";
}
