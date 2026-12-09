namespace StudiaAI.Bypass.Services;

using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StudiaAI.Bypass.Models;
using StudiaAI.Bypass.Native;

public sealed class XueTongBypassService : BackgroundService
{
    private readonly BypassConfig _config;
    private readonly ILogger<XueTongBypassService> _logger;
    private readonly PreloadInjector _preloadInjector;
    private readonly FridaBridge _fridaBridge;
    private Process? _xueTongProcess;
    private Process? _yourAppProcess;
    private CancellationTokenSource? _executeCts;

    public event EventHandler<QuestionPayload>? QuestionReceived;

    public XueTongBypassService(
        IOptions<BypassConfig> config,
        ILogger<XueTongBypassService> logger,
        PreloadInjector preloadInjector,
        FridaBridge fridaBridge)
    {
        _config = config.Value;
        _logger = logger;
        _preloadInjector = preloadInjector;
        _fridaBridge = fridaBridge;
        _fridaBridge.QuestionReceived += (s, e) => QuestionReceived?.Invoke(s, e);
    }

    public bool IsRunning => _xueTongProcess != null && !_xueTongProcess.HasExited;

    /// <summary>
    /// 手动启动绕过服务（用于 --auto-bypass 模式）
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (IsRunning) return;
        
        _executeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _logger.LogInformation("Starting XueTong bypass service manually...");

        // 1. 准备 preload 脚本
        string? preloadPath = null;
        if (_config.UsePreload)
        {
            preloadPath = _preloadInjector.PreparePreloadScript();
        }

        // 2. 启动学习通
        if (!await StartXueTongAsync(preloadPath, _executeCts.Token))
        {
            _logger.LogError("Failed to start XueTong, bypass service stopping");
            return;
        }

        // 3. 启动 Frida（如果启用）
        if (_config.UseFrida)
        {
            _logger.LogInformation("Frida bridge will auto-attach");
        }

        // 4. 定期退出全屏
        _ = Task.Run(() => ExitFullscreenLoopAsync(_executeCts.Token), _executeCts.Token);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // BackgroundService 自动启动模式
        await StartAsync(stoppingToken);
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task<bool> StartXueTongAsync(string? preloadPath, CancellationToken token)
    {
        if (!File.Exists(_config.XueTongExePath))
        {
            _logger.LogError("XueTong exe not found: {Path}", _config.XueTongExePath);
            return false;
        }

        var args = _config.UsePreload && preloadPath != null
            ? _preloadInjector.GetLaunchArguments(preloadPath)
            : new[] { _config.XueTongExePath };

        _logger.LogInformation("Starting XueTong: {Exe} {Args}", _config.XueTongExePath, string.Join(" ", args));

        _xueTongProcess = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = args[0],
                Arguments = string.Join(" ", args.Skip(1)),
                UseShellExecute = false,
                CreateNoWindow = false,
                WorkingDirectory = Path.GetDirectoryName(_config.XueTongExePath)
            },
            EnableRaisingEvents = true
        };

        _xueTongProcess.Exited += (s, e) =>
        {
            _logger.LogWarning("XueTong process exited with code {Code}", _xueTongProcess.ExitCode);
        };

        var started = _xueTongProcess.Start();
        if (!started) return false;

        await Task.Delay(3000, token);
        return !_xueTongProcess.HasExited;
    }

    private async Task ExitFullscreenLoopAsync(CancellationToken token)
    {
        if (!_config.AutoExitFullscreen) return;

        while (!token.IsCancellationRequested)
        {
            try
            {
                Win32.ExitAllXueTongFullscreen();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "ExitFullscreen loop error");
            }
            await Task.Delay(2000, token);
        }
    }

    public override void Dispose()
    {
        _logger.LogInformation("Stopping XueTong bypass service...");

        try { _fridaBridge?.Dispose(); } catch { }
        try { _preloadInjector?.Cleanup(); } catch { }

        try
        {
            if (_xueTongProcess != null && !_xueTongProcess.HasExited)
            {
                _xueTongProcess.Kill(true);
                _xueTongProcess.WaitForExit(5000);
            }
        }
        catch { }

        try
        {
            if (_yourAppProcess != null && !_yourAppProcess.HasExited)
            {
                _yourAppProcess.Kill(true);
                _yourAppProcess.WaitForExit(5000);
            }
        }
        catch { }

        base.Dispose();
    }
}