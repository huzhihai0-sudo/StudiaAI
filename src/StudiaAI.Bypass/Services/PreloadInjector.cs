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

    public PreloadInjector(IOptions<BypassConfig> config, ILogger<PreloadInjector> logger)
    {
        _config = config.Value;
        _logger = logger;
    }

    public string PreparePreloadScript()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = "StudiaAI.Bypass.Resources.preload_bypass.js";

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"Embedded resource not found: {resourceName}");

        using var reader = new StreamReader(stream, Encoding.UTF8);
        var script = reader.ReadToEnd();

        script = script.Replace("__OUTPUT_QUESTIONS_PATH__", _config.OutputQuestionsPath.Replace("\\", "\\\\"));
        script = script.Replace("__XUETONG_EXE__", _config.XueTongExePath.Replace("\\", "\\\\"));

        var tempPath = Path.Combine(Path.GetTempPath(), $"studiaai_preload_{Guid.NewGuid():N}.js");
        File.WriteAllText(tempPath, script, Encoding.UTF8);
        _injectedPreloadPath = tempPath;
        _logger.LogInformation("Preload script prepared: {Path}", tempPath);
        return tempPath;
    }

    public string[] GetLaunchArguments(string preloadPath)
    {
        return new[]
        {
            _config.XueTongExePath,
            $"--preload={preloadPath}",
            "--disable-gpu-sandbox",
            "--no-sandbox"
        };
    }

    public void Cleanup()
    {
        if (_injectedPreloadPath != null && File.Exists(_injectedPreloadPath))
        {
            try { File.Delete(_injectedPreloadPath); } catch { }
        }
    }
}