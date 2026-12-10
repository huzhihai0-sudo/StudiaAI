namespace StudiaAI.Bypass.Services;

using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StudiaAI.Bypass.Models;

public sealed class PreloadInjector
{
    private readonly BypassConfig _config;
    private readonly ILogger<PreloadInjector> _logger;
    private string? _injectedPreloadPath;
    private string? _injectedExamPreloadPath;

    public PreloadInjector(IOptions<BypassConfig> config, ILogger<PreloadInjector> logger)
    {
        _config = config.Value;
        _logger = logger;
    }

    public string PreparePreloadScript(bool examMode = false)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = examMode
            ? "StudiaAI.Bypass.Resources.preload_bypass_exam.js"
            : "StudiaAI.Bypass.Resources.preload_bypass.js";

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"Embedded resource not found: {resourceName}");

        using var reader = new StreamReader(stream, Encoding.UTF8);
        var script = reader.ReadToEnd();

        script = script.Replace("__OUTPUT_QUESTIONS_PATH__", _config.OutputQuestionsPath.Replace("\\", "\\\\"));
        script = script.Replace("__XUETONG_EXE__", _config.XueTongExePath.Replace("\\", "\\\\"));
        script = script.Replace("__ALLOWED_API_DOMAINS__", _config.AllowedApiDomains);

        var suffix = examMode ? "exam" : "normal";
        var tempPath = Path.Combine(Path.GetTempPath(), $"studiaai_preload_{suffix}_{Guid.NewGuid():N}.js");
        File.WriteAllText(tempPath, script, Encoding.UTF8);

        if (examMode) _injectedExamPreloadPath = tempPath;
        else _injectedPreloadPath = tempPath;

        _logger.LogInformation("Preload script prepared ({Mode}): {Path}", examMode ? "EXAM" : "NORMAL", tempPath);
        return tempPath;
    }

    public string[] GetLaunchArguments(string preloadPath, bool examMode = false)
    {
        var args = new System.Collections.Generic.List<string>
        {
            _config.XueTongExePath,
            $"--preload={preloadPath}",
            "--disable-gpu-sandbox",
            "--no-sandbox"
        };

        if (examMode)
        {
            args.Add("--disable-features=DesktopCapture");
            args.Add("--disable-web-security"); // 允许跨域 AI API
            args.Add("--allow-running-insecure-content");
        }

        return args.ToArray();
    }

    public void Cleanup()
    {
        if (_injectedPreloadPath != null && File.Exists(_injectedPreloadPath))
        {
            try { File.Delete(_injectedPreloadPath); } catch { }
        }
        if (_injectedExamPreloadPath != null && File.Exists(_injectedExamPreloadPath))
        {
            try { File.Delete(_injectedExamPreloadPath); } catch { }
        }
    }
}
