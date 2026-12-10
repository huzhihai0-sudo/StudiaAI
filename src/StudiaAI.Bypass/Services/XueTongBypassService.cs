namespace StudiaAI.Bypass.Services;

using System.Diagnostics;
using System.Text.Json;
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
    private CancellationTokenSource? _executeCts;
    private Task? _monitorTask;
    private Task? _protectTask;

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
    public bool ExamMode => _config.ExamMode;

    /// <summary>
    /// 启动绕过服务（支持考试模式）
    /// </summary>
    public async Task StartAsync(bool examMode = false, CancellationToken cancellationToken = default)
    {
        if (IsRunning) return;
        
        _executeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _logger.LogInformation("Starting XueTong bypass service (examMode={ExamMode})...", examMode);

        // 1. 准备 preload 脚本
        string? preloadPath = null;
        if (_config.UsePreload)
        {
            preloadPath = _preloadInjector.PreparePreloadScript(examMode);
        }

        // 2. 启动学习通
        if (!await StartXueTongAsync(preloadPath, examMode, _executeCts.Token))
        {
            _logger.LogError("Failed to start XueTong, bypass service stopping");
            return;
        }

        // 3. 启动 Frida（如果启用）
        if (_config.UseFrida)
        {
            _fridaBridge.EnableExamMode(examMode);
            _logger.LogInformation("Frida bridge will auto-attach (examMode={ExamMode})", examMode);
        }

        // 4. 考试模式增强：启动监控和保护任务
        if (examMode)
        {
            _monitorTask = Task.Run(() => MonitorLoopAsync(_executeCts.Token), _executeCts.Token);
            _protectTask = Task.Run(() => ProtectLoopAsync(_executeCts.Token), _executeCts.Token);
        }

        // 5. 定期退出全屏
        _ = Task.Run(() => ExitFullscreenLoopAsync(_executeCts.Token), _executeCts.Token);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // BackgroundService 自动启动模式（默认非考试模式）
        await StartAsync(false, stoppingToken);
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task<bool> StartXueTongAsync(string? preloadPath, bool examMode, CancellationToken token)
    {
        if (!File.Exists(_config.XueTongExePath))
        {
            _logger.LogError("XueTong exe not found: {Path}", _config.XueTongExePath);
            return false;
        }

        var args = _config.UsePreload && preloadPath != null
            ? _preloadInjector.GetLaunchArguments(preloadPath, examMode)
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
        
        if (_xueTongProcess.HasExited) return false;

        // 考试模式：立即硬化学习通窗口
        if (examMode)
        {
            await Task.Delay(1000, token);
            Win32.ExitAllXueTongFullscreen();
            if (_config.RestoreXueTongWindows) Win32.RestoreXueTongWindows();
        }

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

    // ===== 考试模式增强：监控学习通窗口状态 =====
    private async Task MonitorLoopAsync(CancellationToken token)
    {
        _logger.LogInformation("Exam monitor loop started");
        
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (_config.RestoreXueTongWindows)
                {
                    Win32.RestoreXueTongWindows();
                }
                
                // 检查学习通是否还在运行
                var procs = Process.GetProcessesByName("cxstudy");
                if (procs.Length == 0)
                {
                    _logger.LogWarning("cxstudy.exe not found, waiting for restart...");
                    // 等待重启
                    await Task.Delay(5000, token);
                    continue;
                }

                // 记录窗口状态
                foreach (var proc in procs)
                {
                    if (proc.MainWindowHandle != IntPtr.Zero)
                    {
                        var title = Win32.GetWindowTitle(proc.MainWindowHandle);
                        var className = Win32.GetWindowClassName(proc.MainWindowHandle);
                        _logger.LogDebug("XueTong window: {Title} [{Class}]", title, className);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Monitor loop error");
            }
            
            await Task.Delay(_config.MonitorIntervalMs, token);
        }
    }

    // ===== 考试模式增强：保护我方窗口不被干扰 =====
    private async Task ProtectLoopAsync(CancellationToken token)
    {
        _logger.LogInformation("Exam protect loop started (own windows)");
        
        // 获取我方窗口句柄需要从主窗口传入，这里通过回调或事件获取
        // 暂时记录日志，实际保护在 AntiControlService 中实现
        
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (_config.ProtectOwnWindows)
                {
                    // 这里可以添加对自己窗口的保护逻辑
                    // 实际的窗口句柄在 AntiControlService 中管理
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Protect loop error");
            }
            
            await Task.Delay(_config.MonitorIntervalMs, token);
        }
    }

    public override void Dispose()
    {
        _logger.LogInformation("Stopping XueTong bypass service...");

        try { _executeCts?.Cancel(); } catch { }
        try { _monitorTask?.Wait(3000); } catch { }
        try { _protectTask?.Wait(3000); } catch { }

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

        base.Dispose();
    }
}
