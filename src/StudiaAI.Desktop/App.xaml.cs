using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StudiaAI.Bypass.Models;
using StudiaAI.Bypass.Services;
using StudiaAI.Core;
using StudiaAI.AI;
using StudiaAI.Storage;
using StudiaAI.LocalBridge;

namespace StudiaAI.Desktop;

public partial class App : Application
{
    public static bool IsDark { get; private set; } = true;
    private IHost? _host;
    private BypassHotkeyManager? _bypassHotkeyManager;
    private bool _isAutoBypass = false;
    private bool _isMinimized = false;
    private bool _isService = false;

    public static IServiceProvider Services { get; private set; } = null!;

    public static void SetTheme(bool dark)
    {
        IsDark = dark;
        var d = Current.Resources.MergedDictionaries;
        d.Clear();
        d.Add(new ResourceDictionary
        {
            Source = new Uri(dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative)
        });
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        // 解析命令行参数
        ParseCommandLine(e.Args);

        var basePath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";

        _host = Host.CreateDefaultBuilder()
            .ConfigureAppConfiguration(cfg =>
            {
                cfg.SetBasePath(basePath)
                   .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true);
            })
            .ConfigureServices((ctx, services) =>
            {
                // Core services
                services.AddSingleton<QuestionGate>();
                services.AddSingleton<Debouncer>();
                services.AddSingleton<PasswordSecretStore>();

                // AI
                services.AddSingleton<OpenAiCompatibleProvider>();
                services.AddSingleton<MockProvider>();

                // Storage
                services.AddSingleton<Database>();
                services.AddSingleton<AnalysisService>();

                // LocalBridge
                services.AddSingleton<BridgeServer>();

                // === Bypass Module ===
                services.Configure<BypassConfig>(ctx.Configuration.GetSection("Bypass"));
                services.AddSingleton<PreloadInjector>();
                // FridaBridge 需要注册为 Singleton 以便 XueTongBypassService 注入
                services.AddSingleton<FridaBridge>();
                services.AddHostedService<XueTongBypassService>();
                services.AddHostedService<QuestionExtractor>();

                // WPF
                services.AddSingleton<MainWindow>();
                services.AddSingleton<OverlayWindow>();
                services.AddSingleton<BypassHotkeyManager>();
            })
            .ConfigureLogging(logging =>
            {
                logging.AddConsole();
                logging.AddDebug();
                logging.SetMinimumLevel(_isService ? LogLevel.Information : LogLevel.Debug);
            })
            .Build();

        Services = _host.Services;

        // 启动所有后台服务（包括绕过）
        await _host.StartAsync();

        // 获取绕过热键管理器并注册热键
        _bypassHotkeyManager = _host.Services.GetRequiredService<BypassHotkeyManager>();

        // 处理不同启动模式
        if (_isService)
        {
            // 服务模式：后台运行，无 UI
            // 服务模式不显示窗口，仅后台运行
            return;
        }

        if (_isAutoBypass)
        {
            // 自动绕过模式：最小化启动，不显示主窗口

            // 启动绕过服务
            var bypassService = _host.Services.GetRequiredService<XueTongBypassService>();
            await bypassService.StartAsync(CancellationToken.None);

            if (_isMinimized)
            {
                // 最小化到托盘或完全隐藏
                var mainWindow = _host.Services.GetRequiredService<MainWindow>();
                mainWindow.Hide();
                mainWindow.WindowState = WindowState.Minimized;
                mainWindow.ShowInTaskbar = false;
            }
        }
        else
        {
            // 普通模式：显示主窗口
            var mainWindow = _host.Services.GetRequiredService<MainWindow>();
            mainWindow.Show();
        }

        base.OnStartup(e);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _bypassHotkeyManager?.Dispose();
        await _host?.StopAsync(TimeSpan.FromSeconds(10));
        _host?.Dispose();
        base.OnExit(e);
    }

    private void ParseCommandLine(string[] args)
    {
        _isAutoBypass = args.Contains("--auto-bypass");
        _isMinimized = args.Contains("--minimized");
        _isService = args.Contains("--service");

        // 兼容单字母参数
        if (args.Contains("-a")) _isAutoBypass = true;
        if (args.Contains("-m")) _isMinimized = true;
        if (args.Contains("-s")) _isService = true;
    }
}