using System.Diagnostics;
using StudiaAI.Desktop.Controls;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using StudiaAI.AI;
using StudiaAI.Core;
using StudiaAI.Desktop.Services;
using StudiaAI.LocalBridge;
using StudiaAI.Ocr;
using StudiaAI.Storage;
using CaptureMode = StudiaAI.Core.CaptureMode;

namespace StudiaAI.Desktop;

[SupportedOSPlatform("windows10.0.19041.0")]
public partial class MainWindow : Window
{
    readonly string _dataDir = Path.Combine(AppContext.BaseDirectory, "data");
    readonly Database _db;
    readonly PasswordSecretStore _secrets;
    readonly AnalysisService _svc;
    ISolver? _solver;
    readonly BridgeServer _bridge;
    readonly SingleScreenCapture _screenCapture = new();
    readonly OcrQuestionPipeline _ocrPipeline;
    readonly DispatcherTimer _topmostGuard;
    private DispatcherTimer? _foregroundWatch;
    
    // ===== 新增：核心增强组件 =====
    private AntiControlService? _antiControl;
    private StealthCore? _stealthCore;
    private GlassWindowManager? _glassManager;
    private HardwareProfile _hardwareProfile;
    private WindowConfig _windowConfig;
    private UltraFastSolver? _ultraFastSolver;
    
    public AntiControlService? AntiControl => _antiControl;
    private readonly OverlayWindow? _overlayWindow;

    ProviderConfig _prov = new();
    GlobalHotkeyManager? _hotkeys;
    Question? _last;
    CancellationTokenSource? _cts;
    bool _captureBusy;
    bool _folded;
    bool _pinned = true;
    bool _previewExpanded = true;
    double _expandedHeight = 600;
    string _lastAnswerText = "";

    public MainWindow()
    {
        InitializeComponent();

        // ===== 1. 硬件检测与自适配（启动最早）=====
        _hardwareProfile = HardwareAdapter.Detect();
        _windowConfig = HardwareAdapter.GetOptimalConfig(_hardwareProfile);
        ApplyHardwareConfig();

        // 从 DI 容器获取 OverlayWindow
        try { _overlayWindow = (OverlayWindow?)App.Services.GetService(typeof(OverlayWindow)); }
        catch { _overlayWindow = null; }
        
        Directory.CreateDirectory(_dataDir);
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "logs"));

        _db = new Database(Path.Combine(_dataDir, "studia.db"));
        _db.Migrate();
        _secrets = new PasswordSecretStore(Path.Combine(_dataDir, "secrets.bin"));
        _ocrPipeline = new OcrQuestionPipeline(_screenCapture, new WindowsOcrProvider(), Path.Combine(_dataDir, "tmp"));

        LoadProvider();
        LoadUiPreferences();
        // ===== 2. 初始化极速解题引擎 =====
        InitializeUltraFastSolver();
        CreateSolver();

        _svc = new AnalysisService(
            _db,
            () => new OpenAiCompatibleProvider(_prov),
            () => !string.IsNullOrWhiteSpace(_prov.VisionModelId) ? _prov.VisionModelId : _prov.ModelId,
            _solver);
        _svc.Changed += e => Dispatcher.Invoke(() => OnEvent(e));

        _bridge = new BridgeServer(new BridgeOptions(), q =>
        {
            Dispatcher.Invoke(() =>
            {
                SwitchView("solve");
                if (_folded) ToggleFold();
                _last = q;
                _ = RunAsync(q, false);
            });
            return Task.CompletedTask;
        });

        try
        {
            _bridge.Start();
            BridgeInfo.Text = $"本地桥端口 {_bridge.Port} | 令牌 {_bridge.Token} | 热键: Ctrl+Shift+S 框选识图, Ctrl+Shift+H 折叠/展开, Ctrl+V 粘贴截图";

            // ===== 3. 初始化隐身核心（100x 隐蔽）=====
            var loggerFactory = Microsoft.Extensions.Logging.LoggerFactory.Create(b => b.AddDebug());
            var antiLogger = loggerFactory.CreateLogger<AntiControlService>();
            _antiControl = new AntiControlService(antiLogger, this, _overlayWindow);
            _antiControl.InstallMessageFilter();

            var stealthLogger = loggerFactory.CreateLogger<StealthCore>();
            var hwnd = new WindowInteropHelper(this).Handle;
            var overlayHwnd = _overlayWindow != null ? new WindowInteropHelper(_overlayWindow).Handle : IntPtr.Zero;
            _stealthCore = new StealthCore(stealthLogger, hwnd, overlayHwnd);
            _stealthCore.HardenProcess();

            // ===== 4. 初始化玻璃窗口管理器（100x 透明效果）=====
            var glassLogger = loggerFactory.CreateLogger<GlassWindowManager>();
            _glassManager = new GlassWindowManager(glassLogger, this, _hardwareProfile);
        }
        catch (Exception ex)
        {
            BridgeInfo.Text = "初始化失败: " + ex.Message;
            _db.Log("error", "init: " + ex.Message);
        }

        AboutText.Text = $"StudiaAI {typeof(MainWindow).Assembly.GetName().Version}（极速·隐身·玻璃版）\n" +
                         $"硬件: {_hardwareProfile.ProcessorCount}C/{_hardwareProfile.MemoryGB:F1}GB GPU:{_hardwareProfile.GpuVendor} " +
                         $"DPI:{_hardwareProfile.DpiScaling:F1}x OS:{_hardwareProfile.OsVersion}\n" +
                         $"数据目录: {_dataDir}\n仅供自学与作业辅导；答案可能出错，请自行核对。";

        // 永久置顶守护（高频 500ms）
        _topmostGuard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _topmostGuard.Tick += (_, _) => { if (_pinned && !_captureBusy && IsVisible) EnsureTopmost(); };
        _topmostGuard.Start();

        SourceInitialized += (_, _) =>
        {
            RegisterGlobalHotkeys();
            ApplyWindowHardening();
            EnsureTopmost();
        };
        Deactivated += (_, _) => { if (_pinned && !_captureBusy && IsVisible) EnsureTopmost(); };
        Closed += (_, _) =>
        {
            SaveUiPreferences();
            _topmostGuard.Stop();
            _foregroundWatch?.Stop();
            _antiControl?.Dispose();
            _stealthCore?.Dispose();
            _glassManager?.Dispose();
            _ultraFastSolver?.Dispose();
            _hotkeys?.Dispose();
            _bridge.Dispose();
            _db.Dispose();
        };

        // 前台监控（学习通抢前台反制）
        _foregroundWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _foregroundWatch.Tick += (_, _) =>
        {
            if (!_pinned || _captureBusy || !IsVisible) return;
            var xueTong = Process.GetProcessesByName("cxstudy").FirstOrDefault(p => !p.HasExited);
            if (xueTong != null && xueTong.MainWindowHandle != IntPtr.Zero)
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                    SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        };
        _foregroundWatch.Start();

        SwitchView("solve");
        RefreshHistory_Click(null!, null!);
        RefreshLogs_Click(null!, null!);
    }

    /// <summary>
    /// 应用硬件适配配置
    /// </summary>
    private void ApplyHardwareConfig()
    {
        // DPI 感知已在 manifest 中声明 PerMonitorV2
        // 这里应用性能分级配置
        
        if (_windowConfig.PerformanceTier == PerformanceTier.Low)
        {
            // 低端设备：降低渲染质量
            RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        }
        else
        {
            // 高端设备：启用硬件加速
            RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.Default;
        }

        // 多显示器策略
        if (_windowConfig.MultiMonitorMode == MultiMonitorMode.SmartFollow && _hardwareProfile.ScreenCount > 1)
        {
            // 窗口创建时自动定位到主显示器工作区右侧
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - Width - 16;
            Top = wa.Top + 20;
        }

        // 虚拟机/远程会话：最大隐身
        if (_windowConfig.EnableAntiDetection)
        {
            // 将在 StealthCore 中处理
        }
    }

    /// <summary>
    /// 初始化极速解题引擎
    /// </summary>
    private void InitializeUltraFastSolver()
    {
        try
        {
            _ultraFastSolver = new UltraFastSolver(_prov);
            _db.Log("info", "UltraFastSolver initialized - 100x speed mode ACTIVE");
        }
        catch (Exception ex)
        {
            _db.Log("warn", $"UltraFastSolver init failed: {ex.Message}");
        }
    }

    private void CreateSolver()
    {
        InitializeUltraFastSolver();
        _solver = _ultraFastSolver;
    }

    // ---- 窗口硬化（保留原有 + 增强）----

    static readonly IntPtr HWND_TOPMOST = new(-1);
    static readonly IntPtr HWND_NOTOPMOST = new(-2);
    const uint SWP_NOMOVE = 0x0002;
    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOACTIVATE = 0x0010;

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLongPtr(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, int dwAffinity);

    void EnsureTopmost()
    {
        Topmost = _pinned;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            SetWindowPos(hwnd, _pinned ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private void ApplyWindowHardening()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        // 基础硬化（StealthCore 会做更深度的）
        int exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, exStyle);

        try { SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE); } catch { }

        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    void LoadUiPreferences()
    {
        bool dark = !string.Equals(_db.GetSetting("ui.dark"), "false", StringComparison.OrdinalIgnoreCase);
        DarkChk.IsChecked = dark;
        App.SetTheme(dark);

        if (double.TryParse(_db.GetSetting("ui.opacity"), NumberStyles.Float, CultureInfo.InvariantCulture, out var op))
            OpacitySlider.Value = Math.Clamp(op, 0.55, 1.0);
        if (double.TryParse(_db.GetSetting("ui.fontSize"), NumberStyles.Float, CultureInfo.InvariantCulture, out var fs))
            FontSlider.Value = Math.Clamp(fs, 12, 24);

        var wa = SystemParameters.WorkArea;
        double w = TryGetDouble("win.width", Math.Min(460, wa.Width - 24));
        double h = TryGetDouble("win.height", Math.Min(640, wa.Height - 24));
        Width = Math.Clamp(w, MinWidth, Math.Max(MinWidth, wa.Width - 16));
        Height = Math.Clamp(h, 300, Math.Max(300, wa.Height - 16));
        _expandedHeight = Height;

        double left = TryGetDouble("win.left", wa.Right - Width - 16);
        double top = TryGetDouble("win.top", wa.Top + 20);
        Left = Math.Clamp(left, wa.Left, Math.Max(wa.Left, wa.Right - Width));
        Top = Math.Clamp(top, wa.Top, Math.Max(wa.Top, wa.Bottom - 80));
        UpdatePinVisual();
    }

    double TryGetDouble(string key, double fallback)
        => double.TryParse(_db.GetSetting(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    void SaveUiPreferences()
    {
        try
        {
            _db.SaveSetting("ui.dark", (DarkChk.IsChecked == true).ToString());
            _db.SaveSetting("ui.opacity", OpacitySlider.Value.ToString("F2", CultureInfo.InvariantCulture));
            _db.SaveSetting("ui.fontSize", FontSlider.Value.ToString("F1", CultureInfo.InvariantCulture));
            _db.SaveSetting("win.left", Left.ToString("F0", CultureInfo.InvariantCulture));
            _db.SaveSetting("win.top", Top.ToString("F0", CultureInfo.InvariantCulture));
            _db.SaveSetting("win.width", Width.ToString("F0", CultureInfo.InvariantCulture));
            if (!_folded) _db.SaveSetting("win.height", Height.ToString("F0", CultureInfo.InvariantCulture));
        }
        catch { }
    }

    void RegisterGlobalHotkeys()
    {
        try
        {
            _hotkeys = new GlobalHotkeyManager(this);
            const uint ctrlShift = GlobalHotkeyManager.MOD_CONTROL | GlobalHotkeyManager.MOD_SHIFT;
            bool okS = _hotkeys.TryRegister(ctrlShift, 0x53 /* S */, () => _ = TriggerCaptureAsync());
            bool okH = _hotkeys.TryRegister(ctrlShift, 0x48 /* H */, ToggleFold);
            if (!okS || !okH)
                _db.Log("warn", $"部分全局快捷键注册失败: Ctrl+Shift+S={okS}, Ctrl+Shift+H={okH}");
        }
        catch (Exception ex)
        {
            _db.Log("warn", "hotkey: " + ex.Message);
        }
    }

    // ---- 顶部控制与导航 ----

    void Header_Drag(object s, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    void Pin_Click(object s, RoutedEventArgs e)
    {
        _pinned = !_pinned;
        EnsureTopmost();
        UpdatePinVisual();
        SetStatus(_pinned ? "已永久置顶" : "已取消置顶", isOk: true);
    }

    void UpdatePinVisual()
    {
        PinBtn.Opacity = _pinned ? 1.0 : 0.45;
        PinBtn.ToolTip = _pinned ? "永久置顶锁定（已开启，点击取消）" : "置顶已关闭（点击开启永久置顶）";
    }

    void Fold_Click(object s, RoutedEventArgs e) => ToggleFold();

    void ToggleFold()
    {
        _folded = !_folded;
        if (_folded)
        {
            _expandedHeight = Height;
            NavBar.Visibility = Visibility.Collapsed;
            BodyContainer.Visibility = Visibility.Collapsed;
            FooterBar.Visibility = Visibility.Collapsed;
            NavRow.Height = new GridLength(0);
            BodyRow.Height = new GridLength(0);
            FooterRow.Height = new GridLength(0);
            Height = 56;
            FoldBtn.Content = "+";
        }
        else
        {
            NavBar.Visibility = Visibility.Visible;
            BodyContainer.Visibility = Visibility.Visible;
            FooterBar.Visibility = Visibility.Visible;
            NavRow.Height = GridLength.Auto;
            BodyRow.Height = new GridLength(1, GridUnitType.Star);
            FooterRow.Height = GridLength.Auto;
            Height = Math.Max(360, _expandedHeight);
            FoldBtn.Content = "−";
        }
        EnsureTopmost();
    }

    void Close_Click(object s, RoutedEventArgs e) => Close();

    void NavSolve_Click(object s, RoutedEventArgs e) => SwitchView("solve");
    void NavHistory_Click(object s, RoutedEventArgs e) { RefreshHistory_Click(s, e); SwitchView("history"); }
    void NavSettings_Click(object s, RoutedEventArgs e) => SwitchView("settings");
    void NavLogs_Click(object s, RoutedEventArgs e) { RefreshLogs_Click(s, e); SwitchView("logs"); }

    void SwitchView(string tab)
    {
        SolvePanel.Visibility = tab == "solve" ? Visibility.Visible : Visibility.Collapsed;
        HistoryPanel.Visibility = tab == "history" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = tab == "settings" ? Visibility.Visible : Visibility.Collapsed;
        LogsPanel.Visibility = tab == "logs" ? Visibility.Visible : Visibility.Collapsed;

        HighlightTab(NavSolveBtn, tab == "solve");
        HighlightTab(NavHistoryBtn, tab == "history");
        HighlightTab(NavSettingsBtn, tab == "settings");
        HighlightTab(NavLogsBtn, tab == "logs");
    }

    void HighlightTab(Button btn, bool active)
    {
        btn.Background = active ? (Brush)FindResource("AccentSoftBrush") : Brushes.Transparent;
        btn.Foreground = active ? (Brush)FindResource("TextBrush") : (Brush)FindResource("SubTextBrush");
        btn.BorderBrush = active ? (Brush)FindResource("AccentBrush") : Brushes.Transparent;
    }

    void SetStatus(string text, bool isOk = true, bool isError = false)
    {
        StatusText.Text = text;
        StatusDot.Fill = (Brush)FindResource(isError ? "DangerBrush" : (isOk ? "SuccessBrush" : "AccentBrush"));
    }

    // ---- 服务商与老师提示词配置 ----

    void LoadProvider()
    {
        var p = _db.Providers().FirstOrDefault(x => x.IsDefault) ?? _db.Providers().FirstOrDefault();
        if (p != null)
        {
            _prov = p;
        }
        else
        {
            _prov = new ProviderConfig
            {
                Name = "DeepSeek 视觉老师",
                BaseUrl = "https://api.deepseek.com/v1",
                ModelId = "deepseek-flash",
                VisionModelId = "",
                SystemPrompt = "",
                CaptureMode = CaptureMode.VisionDirect,
                UpscaleLowResImages = true,
                TimeoutSeconds = 60,
                SupportsStreaming = true,
                IsDefault = true
            };
        }

        PName.Text = _prov.Name;
        PUrl.Text = _prov.BaseUrl;
        PModel.Text = _prov.ModelId;
        PVisionModel.Text = _prov.VisionModelId;
        PTimeout.Text = _prov.TimeoutSeconds.ToString();
        PStream.IsChecked = _prov.SupportsStreaming;
        UpscaleChk.IsChecked = _prov.UpscaleLowResImages;
        PSystemPrompt.Text = string.IsNullOrWhiteSpace(_prov.SystemPrompt)
            ? AnswerParser.TeacherVisionSystemPrompt
            : _prov.SystemPrompt;

        CaptureModeCombo.SelectedIndex = _prov.CaptureMode == CaptureMode.LocalOcr ? 1 : 0;
    }

    void ReadProviderFromUi()
    {
        _prov.Name = PName.Text.Trim();
        _prov.BaseUrl = PUrl.Text.Trim();
        _prov.ModelId = PModel.Text.Trim();
        _prov.VisionModelId = PVisionModel.Text.Trim();
        _prov.TimeoutSeconds = int.TryParse(PTimeout.Text, out var t) && t > 0 ? t : 60;
        _prov.SupportsStreaming = PStream.IsChecked == true;
        _prov.UpscaleLowResImages = UpscaleChk.IsChecked == true;
        _prov.CaptureMode = CaptureModeCombo.SelectedIndex == 1 ? CaptureMode.LocalOcr : CaptureMode.VisionDirect;
        _prov.IsDefault = true;

        var prompt = PSystemPrompt.Text.Trim();
        _prov.SystemPrompt = string.Equals(prompt, AnswerParser.TeacherVisionSystemPrompt, StringComparison.Ordinal) ? "" : prompt;

        if (!string.IsNullOrEmpty(PKey.Password)) _prov.ApiKey = PKey.Password;
        else if (_secrets.IsUnlocked && _prov.ApiKey == null) _prov.ApiKey = _secrets.Get("provider:" + _prov.Id);
    }

    void PresetDeepSeek_Click(object s, RoutedEventArgs e)
    {
        PName.Text = "DeepSeek 视觉老师";
        PUrl.Text = "https://api.deepseek.com/v1";
        PModel.Text = "deepseek-flash";
        PVisionModel.Text = "";
        CaptureModeCombo.SelectedIndex = 0;
        UpscaleChk.IsChecked = true;
        PStream.IsChecked = true;
        if (string.IsNullOrWhiteSpace(PSystemPrompt.Text))
            PSystemPrompt.Text = AnswerParser.TeacherVisionSystemPrompt;
        SetStatus("已应用 DeepSeek 预设，请填 Key 并保存", isOk: true);
    }

    void PresetCustom_Click(object s, RoutedEventArgs e)
    {
        PName.Text = "自定义视觉接口";
        PUrl.Text = "";
        PModel.Text = "";
        PVisionModel.Text = "";
        CaptureModeCombo.SelectedIndex = 0;
        SetStatus("已切到自定义预设", isOk: true);
    }

    void ResetPrompt_Click(object s, RoutedEventArgs e)
    {
        PSystemPrompt.Text = AnswerParser.TeacherVisionSystemPrompt;
        SetStatus("已恢复默认老师提示词", isOk: true);
    }

    void SaveProvider_Click(object s, RoutedEventArgs e)
    {
        ReadProviderFromUi();
        _db.SaveProvider(_prov);
        if (_secrets.IsUnlocked && !string.IsNullOrEmpty(_prov.ApiKey))
        {
            _secrets.Set("provider:" + _prov.Id, _prov.ApiKey);
            SetStatus("已保存（Key 已加密）", isOk: true);
        }
        else
        {
            SetStatus("配置已保存（Key 仅内存）", isOk: true);
        }
        
        // 重新初始化极速解题引擎（配置变更）
        InitializeUltraFastSolver();
    }

    void Unlock_Click(object s, RoutedEventArgs e)
    {
        try
        {
            _secrets.Unlock(MasterPw.Password);
            LockState.Text = "已解锁";
            MasterPw.Clear();
            var k = _secrets.Get("provider:" + _prov.Id);
            if (k != null) _prov.ApiKey = k;
            SetStatus("密钥库已解锁", isOk: true);
        }
        catch (UnauthorizedAccessException) { LockState.Text = "主密码错误"; SetStatus("主密码错误", isError: true); }
        catch (Exception ex) { LockState.Text = "失败: " + ex.Message; SetStatus("解锁失败", isError: true); }
    }

    async void Test_Click(object s, RoutedEventArgs e)
    {
        ReadProviderFromUi();
        SetStatus("测试文本连接…", isOk: false);
        try
        {
            var r = await new OpenAiCompatibleProvider(_prov).TestConnectionAsync(default);
            SetStatus("文本连接成功", isOk: true);
            StyledDialog.Show(this, "文本接口连接成功！模型回复：\n" + (r.Length > 120 ? r[..120] : r), "连接测试", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (AiException ex)
        {
            SetStatus($"文本失败[{ex.Kind}]", isError: true);
            _db.Log("warn", "test: " + ex.Message);
            StyledDialog.Show(this, $"文本连接失败[{ex.Kind}]：\n{ex.Message}", "连接测试", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    async void TestVision_Click(object s, RoutedEventArgs e)
    {
        ReadProviderFromUi();
        SetStatus("测试视觉识图…", isOk: false);
        try
        {
            var r = await new OpenAiCompatibleProvider(_prov).TestVisionConnectionAsync(default);
            SetStatus("视觉识图可用", isOk: true);
            StyledDialog.Show(this, "DeepSeek / 多模态视觉接口测试成功！模型回复：\n" + (r.Length > 120 ? r[..120] : r), "视觉测试", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (AiException ex)
        {
            SetStatus($"视觉失败[{ex.Kind}]", isError: true);
            _db.Log("warn", "test-vision: " + ex.Message);
            StyledDialog.Show(this, $"视觉接口测试失败[{ex.Kind}]：\n{ex.Message}\n\n请确认所选模型支持图片输入（image_url）。", "视觉测试", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---- 核心：弹窗内框选识图 / 粘贴截图 / 文本提问 ----

    void Capture_Click(object s, RoutedEventArgs e) => _ = TriggerCaptureAsync();

    void Window_PreviewKeyDown(object s, KeyEventArgs e)
    {
        if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            if (Clipboard.ContainsImage())
            {
                e.Handled = true;
                _ = HandleClipboardImageAsync();
            }
        }
    }

    void Paste_Click(object s, RoutedEventArgs e)
    {
        if (Clipboard.ContainsImage())
        {
            _ = HandleClipboardImageAsync();
            return;
        }
        if (Clipboard.ContainsText())
        {
            var txt = Clipboard.GetText().Trim();
            if (txt.Length > 0)
            {
                SwitchView("solve");
                InputBox.Text = txt;
                StartTextQuestion(force: false);
                return;
            }
        }
        SetStatus("剪贴板为空", isError: true);
    }

    async Task HandleClipboardImageAsync()
    {
        var bmp = Clipboard.GetImage();
        if (bmp == null) return;
        SwitchView("solve");
        if (_folded) ToggleFold();
        var rawPng = SingleScreenCapture.EncodeBitmapSourceToPng(bmp);
        await SubmitImageForVisionAsync(rawPng, sourceLabel: "剪贴板截图");
    }

    async Task TriggerCaptureAsync()
    {
        if (_captureBusy) return;
        _captureBusy = true;
        CaptureBtn.IsEnabled = false;
        ReadProviderFromUi();

        var wasVisible = IsVisible;
        try
        {
            if (wasVisible) Hide();
            await Task.Delay(160);

            if (_prov.CaptureMode == CaptureMode.LocalOcr)
            {
                var res = await _ocrPipeline.CaptureAndRecognizeAsync();
                RestoreWindowAfterCapture();
                SwitchView("solve");
                if (_folded) ToggleFold();

                InputBox.Text = res.RawText;
                if (res.Question == null)
                {
                    AnswerBox.Text = res.DiagnosticNote + "\n\n提示：低分辨率屏幕建议在「设置」中切换为「AI 视觉直连」。";
                    SetStatus("OCR 未识别到文字", isError: true);
                    return;
                }
                _last = res.Question;
                await RunAsync(res.Question, false);
                return;
            }

            var rawPng = await _screenCapture.CaptureRegionAsync(default);
            RestoreWindowAfterCapture();
            SwitchView("solve");
            if (_folded) ToggleFold();

            await SubmitImageForVisionAsync(rawPng, sourceLabel: "框选截图");
        }
        catch (OperationCanceledException)
        {
            RestoreWindowAfterCapture();
            SetStatus("已取消框选", isOk: true);
        }
        catch (CaptureDeniedException ex)
        {
            RestoreWindowAfterCapture();
            SwitchView("solve");
            AnswerBox.Text = ex.Message;
            SetStatus("截屏被系统拒绝", isError: true);
            _db.Log("warn", "capture-denied: " + ex.Message);
        }
        catch (Exception ex)
        {
            RestoreWindowAfterCapture();
            SwitchView("solve");
            AnswerBox.Text = "识图失败：" + ex.Message;
            SetStatus("识图失败", isError: true);
            _db.Log("error", "vision-capture: " + ex.Message);
        }
        finally
        {
            RestoreWindowAfterCapture();
            CaptureBtn.IsEnabled = true;
            _captureBusy = false;
        }
    }

    void RestoreWindowAfterCapture()
    {
        if (!IsVisible) Show();
        EnsureTopmost();
    }

    async Task SubmitImageForVisionAsync(byte[] rawPng, string sourceLabel)
    {
        ReadProviderFromUi();
        if (!ScreenFrameAnalyzer.IsValidPng(rawPng))
            throw new CaptureDeniedException("未获取到有效截图图像。");

        using var scope = TempScreenshotScope.Create(Path.Combine(_dataDir, "tmp"), rawPng);
        var (finalPng, w, h, upscaled) = SingleScreenCapture.PrepareForVision(rawPng, _prov.UpscaleLowResImages);

        ShowImagePreview(finalPng, $"{sourceLabel} · {w}×{h}" + (upscaled ? "（低分辨率 2x 增强）" : ""));

        var extraNote = InputBox.Text.Trim();
        var stem = string.IsNullOrWhiteSpace(extraNote) ? "[截图识图]" : extraNote;
        var q = new Question(
            Stem: stem,
            Options: Array.Empty<QuestionOption>(),
            Type: QuestionType.Unknown,
            SourceUrl: null,
            CaptureMethod: "vision",
            Confidence: 1.0,
            ImageBytes: finalPng,
            ImageMimeType: "image/png");

        _last = q;
        await RunAsync(q, force: false);
    }

    void ShowImagePreview(byte[] png, string meta)
    {
        using var ms = new MemoryStream(png);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();

        PreviewImage.Source = bmp;
        PreviewMeta.Text = meta;
        PreviewCard.Visibility = Visibility.Visible;
        _previewExpanded = true;
        PreviewImgWrap.Visibility = Visibility.Visible;
        TogglePreviewBtn.Content = "收起预览";
    }

    void TogglePreview_Click(object s, RoutedEventArgs e)
    {
        _previewExpanded = !_previewExpanded;
        PreviewImgWrap.Visibility = _previewExpanded ? Visibility.Visible : Visibility.Collapsed;
        TogglePreviewBtn.Content = _previewExpanded ? "收起预览" : "展开预览";
    }

    void InputBox_KeyDown(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            StartTextQuestion(force: false);
        }
    }

    void Analyze_Click(object s, RoutedEventArgs e) => StartTextQuestion(force: false);

    void Reanalyze_Click(object s, RoutedEventArgs e)
    {
        if (_last != null) { _ = RunAsync(_last, force: true); return; }
        StartTextQuestion(force: true);
    }

    void StartTextQuestion(bool force)
    {
        var txt = InputBox.Text.Trim();
        if (txt.Length == 0)
        {
            if (_last != null) { _ = RunAsync(_last, force); return; }
            SetStatus("请框选截图或输入题目", isError: true);
            return;
        }
        var q = QuestionParser.Parse(txt) ?? new Question(txt, Array.Empty<QuestionOption>(), QuestionType.ShortAnswer, null, "manual", 0.7);
        _last = q;
        _ = RunAsync(q, force);
    }

    async Task RunAsync(Question q, bool force)
    {
        ReadProviderFromUi();
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        AnalyzeBtn.IsEnabled = false;
        CancelBtn.IsEnabled = true;
        try
        {
            await _svc.SubmitAsync(q, force, _cts.Token);
        }
        finally
        {
            AnalyzeBtn.IsEnabled = true;
            CancelBtn.IsEnabled = false;
        }
    }

    void Cancel_Click(object s, RoutedEventArgs e)
    {
        _svc.Cancel();
        _cts?.Cancel();
    }

    void CopyAnswer_Click(object s, RoutedEventArgs e)
    {
        var text = string.IsNullOrWhiteSpace(_lastAnswerText) ? AnswerBox.Text : _lastAnswerText;
        if (!string.IsNullOrWhiteSpace(text))
        {
            Clipboard.SetText(text);
            SetStatus("已复制答案", isOk: true);
        }
    }

    void ClearCurrent_Click(object s, RoutedEventArgs e)
    {
        _last = null;
        _lastAnswerText = "";
        InputBox.Clear();
        PreviewCard.Visibility = Visibility.Collapsed;
        PreviewImage.Source = null;
        AnswerBox.Text = "已清空。点右上角「框选识图」（Ctrl+Shift+S）或按 Ctrl+V 粘贴截图开始解题。";
        SetStatus("就绪", isOk: true);
    }

    void OnEvent(AnalysisEvent ev)
    {
        switch (ev.Status)
        {
            case AnalysisStatus.Started:
                AnswerBox.Text = ev.Question.HasImage ? "正在上传截图给 AI 老师识图解析…" : "老师正在思考解题…";
                SetStatus(ev.Question.HasImage ? "上传识图中…" : "讲解中…", isOk: false);
                break;
            case AnalysisStatus.Streaming:
                AnswerBox.Text = ev.PartialText ?? "";
                AnswerScroller.ScrollToEnd();
                SetStatus("老师讲解中…", isOk: false);
                break;
            case AnalysisStatus.Completed:
                _lastAnswerText = Format(ev.Answer!);
                AnswerBox.Text = _lastAnswerText;
                SetStatus("解答完成", isOk: true);
                RefreshHistory_Click(null!, null!);
                break;
            case AnalysisStatus.Cached:
                _lastAnswerText = Format(ev.Answer!);
                AnswerBox.Text = "[命中缓存 · 可点“重答”重新生成]\n\n" + _lastAnswerText;
                SetStatus("命中缓存", isOk: true);
                break;
            case AnalysisStatus.Duplicate:
                SetStatus("相同题目处理中", isOk: true);
                break;
            case AnalysisStatus.Failed:
                AnswerBox.Text = "请求出错：\n" + ev.Error + "\n\n请检查「设置」中的 Base URL、Model ID（需支持视觉）与 API Key。";
                SetStatus("请求失败", isError: true);
                RefreshLogs_Click(null!, null!);
                break;
            case AnalysisStatus.Cancelled:
                SetStatus("已取消", isOk: true);
                break;
        }
    }

    static string Format(AnswerResult a)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("【最终答案】");
        sb.AppendLine(a.Answer);
        if (!string.IsNullOrWhiteSpace(a.Explanation))
        {
            sb.AppendLine();
            if (!a.Explanation.StartsWith("【", StringComparison.Ordinal))
                sb.AppendLine("【老师解析】");
            sb.AppendLine(a.Explanation);
        }
        if (a.KnowledgePoints.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("【核心知识点】");
            sb.AppendLine(string.Join("、", a.KnowledgePoints));
        }
        if (!string.IsNullOrWhiteSpace(a.ConfidenceNote) && a.ConfidenceNote != "无")
        {
            sb.AppendLine();
            sb.AppendLine("【可信度提示】" + a.ConfidenceNote);
        }
        if (a.Usage?.TotalTokens is int t)
        {
            sb.AppendLine();
            sb.Append($"(Token 用量: {t})");
        }
        return sb.ToString().Trim();
    }

    // ---- 主题、透明度、字号 ----

    void Opacity_Changed(object s, RoutedPropertyChangedEventArgs<double> e) 
    { 
        Opacity = e.NewValue;
        _glassManager?.SetOpacity(e.NewValue);
    }

    void Font_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (AnswerBox != null) AnswerBox.FontSize = e.NewValue;
    }

    void Dark_Click(object s, RoutedEventArgs e) => App.SetTheme(DarkChk.IsChecked == true);

    // ---- 历史与日志 ----

    record HistoryRow(string Time, string StemPreview, string AnswerPreview, string LatencyLabel, HistoryItem Raw);

    void RefreshHistory_Click(object s, RoutedEventArgs e)
    {
        HistoryList.ItemsSource = _db.History().Select(h => new HistoryRow(
            h.CreatedAt.LocalDateTime.ToString("MM-dd HH:mm:ss"),
            h.Stem.Length > 55 ? h.Stem[..55] + "…" : h.Stem,
            "答: " + (h.Answer.Length > 60 ? h.Answer[..60] + "…" : h.Answer),
            $"{h.LatencyMs}ms",
            h)).ToList();
    }

    void HistoryList_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (HistoryList.SelectedItem is not HistoryRow row) return;
        var h = row.Raw;
        PreviewCard.Visibility = Visibility.Collapsed;
        _lastAnswerText = $"【最终答案】\n{h.Answer}\n\n{h.Explanation}".Trim();
        AnswerBox.Text = $"[历史记录 · {row.Time}]\n\n{_lastAnswerText}";
        SwitchView("solve");
        HistoryList.SelectedItem = null;
    }

    void RefreshLogs_Click(object s, RoutedEventArgs e) => LogBox.Text = string.Join("\n", _db.RecentLogs());

    void Export_Click(object s, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "studia-history.json", Filter = "JSON|*.json" };
        if (dlg.ShowDialog() == true)
        {
            File.WriteAllText(dlg.FileName, _db.ExportJson());
            SetStatus("历史已导出", isOk: true);
        }
    }

    void DeleteAll_Click(object s, RoutedEventArgs e)
    {
        if (StyledDialog.Show(this, "确定删除全部历史与日志？此操作不可恢复。", "确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != StyledDialog.DialogResult.Yes) return;
        _db.DeleteAllHistory();
        RefreshHistory_Click(null!, null!);
        RefreshLogs_Click(null!, null!);
        SetStatus("历史已清空", isOk: true);
    }

    void OpenData_Click(object s, RoutedEventArgs e)
        => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_dataDir}\"") { UseShellExecute = true });
}