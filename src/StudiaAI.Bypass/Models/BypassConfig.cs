namespace StudiaAI.Bypass.Models;

using System.Text.Json;

public sealed record BypassConfig
{
    public string XueTongExePath { get; init; } = @"C:\Program Files\学习通\cxstudy.exe";
    public string XueTongAsarPath { get; init; } = @"C:\Program Files\学习通\resources\app.asar";
    public string FridaScriptPath { get; init; } = "frida_bypass.js";
    public string PreloadScriptPath { get; init; } = "preload_bypass.js";
    public string OutputQuestionsPath { get; init; } = "data/questions.jsonl";
    public bool AutoExitFullscreen { get; init; } = true;
    public bool UseFrida { get; init; } = true;
    public bool UsePreload { get; init; } = true;
    public bool UseBinaryPatch { get; init; } = false;
    public int FridaAttachRetryMs { get; init; } = 2000;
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