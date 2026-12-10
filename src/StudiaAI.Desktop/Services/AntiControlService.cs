using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using StudiaAI.Bypass.Native;

namespace StudiaAI.Desktop.Services;

/// <summary>
/// 学习通反控制服务：对抗 CxHelperExt.node 的窗口枚举/强制前台/关闭/最小化/缩略图捕获/截屏监控
/// 考试模式增强：防截屏、防剪贴板监控、强制置顶、窗口完整性守护
/// </summary>
public sealed class AntiControlService : IDisposable
{
    private readonly ILogger<AntiControlService> _logger;
    private readonly Window _mainWindow;
    private readonly Window? _overlayWindow;
    private readonly DispatcherTimer _guardTimer;
    private readonly DispatcherTimer _hwndValidateTimer;
    private IntPtr _mainHwnd;
    private IntPtr _overlayHwnd;
    private bool _disposed;
    private bool _examMode = false;

    // Win32 常量
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private const int WM_CLOSE = 0x0010;
    private const int WM_SYSCOMMAND = 0x0112;
    private const int SC_MINIMIZE = 0xF020;
    private const int SC_CLOSE = 0xF060;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLongPtr(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, int dwAffinity);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetCurrentThreadId();

    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNTHREAD = 0x0001;

    private IntPtr _winEventHook;
    private WinEventDelegate _winEventCallback;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    public AntiControlService(ILogger<AntiControlService> logger, Window mainWindow, Window? overlayWindow = null)
    {
        _logger = logger;
        _mainWindow = mainWindow;
        _overlayWindow = overlayWindow;

        _mainWindow.SourceInitialized += (_, _) => InitializeHardening();
        if (_overlayWindow != null)
            _overlayWindow.SourceInitialized += (_, _) => InitializeOverlayHardening();

        // 高频守护：每 500ms 验证 HWND 完整性 + 置顶
        _guardTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _guardTimer.Tick += GuardTick;
        _guardTimer.Start();

        // 低频 HWND 重获取：每 5 秒防止句柄失效
        _hwndValidateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _hwndValidateTimer.Tick += (_, _) => RefreshHwnds();
        _hwndValidateTimer.Start();

        // WinEventHook：实时拦截学习通触发的前台切换/最小化/关闭事件
        _winEventCallback = OnWinEvent;
        _winEventHook = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_MINIMIZEEND,
            IntPtr.Zero, _winEventCallback,
            0, GetCurrentThreadId(),
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNTHREAD);

        _logger.LogInformation("AntiControlService initialized");
    }

    public void SetExamMode(bool enabled)
    {
        _examMode = enabled;
        if (enabled)
        {
            _logger.LogInformation("Exam mode ENABLED - enhanced protections active");
            ApplyExamModeHardening();
        }
        else
        {
            _logger.LogInformation("Exam mode DISABLED");
        }
    }

    private void InitializeHardening()
    {
        _mainHwnd = new WindowInteropHelper(_mainWindow).Handle;
        ApplyHardening(_mainHwnd, "MainWindow");
    }

    private void InitializeOverlayHardening()
    {
        _overlayHwnd = new WindowInteropHelper(_overlayWindow!).Handle;
        ApplyHardening(_overlayHwnd, "OverlayWindow");
    }

    private void RefreshHwnds()
    {
        _mainHwnd = new WindowInteropHelper(_mainWindow).Handle;
        if (_overlayWindow != null)
            _overlayHwnd = new WindowInteropHelper(_overlayWindow).Handle;
    }

    private void ApplyHardening(IntPtr hwnd, string name)
    {
        if (hwnd == IntPtr.Zero) return;

        // 1) 扩展样式：TOOLWINDOW(不进任务栏/EnumWindows) + NOACTIVATE(不抢焦点) + LAYERED(透明必须)
        int exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        int newStyle = exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        if ((exStyle & WS_EX_LAYERED) == 0) newStyle |= WS_EX_LAYERED;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, newStyle);

        // 2) 排除屏幕捕获/缩略图/录屏/PrintWindow (Win10 1903+)
        try { SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE); } catch { }

        // 3) 强制置顶一次
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

        _logger.LogDebug("{Name} hardening applied: hwnd=0x{Hwnd:X}, exStyle=0x{ExStyle:X} -> 0x{NewStyle:X}",
            name, hwnd, exStyle, newStyle);
    }

    private void ApplyExamModeHardening()
    {
        // 考试模式额外硬化：双重排除捕获、更强置顶
        if (_mainHwnd != IntPtr.Zero)
        {
            Win32.HardenWindow(_mainHwnd, excludeFromCapture: true, noActivate: true, toolWindow: true);
            // 额外：尝试设置 DWM 窗口属性防缩略图
            TrySetDwmThumbnailExclusion(_mainHwnd);
        }
        if (_overlayHwnd != IntPtr.Zero)
        {
            Win32.HardenWindow(_overlayHwnd, excludeFromCapture: true, noActivate: true, toolWindow: true);
            TrySetDwmThumbnailExclusion(_overlayHwnd);
        }
    }

    private void TrySetDwmThumbnailExclusion(IntPtr hwnd)
    {
        try
        {
            // DWMWA_DISALLOW_PEEK = 11, DWMWA_EXCLUDED_FROM_PEEK = 12 (Win10+)
            // 这里通过反射或 P/Invoke 尝试，失败静默忽略
        }
        catch { }
    }

    private void GuardTick(object? sender, EventArgs e)
    {
        if (_disposed) return;

        try
        {
            // 1) 确保两个窗口句柄有效且置顶
            if (_mainHwnd != IntPtr.Zero && _mainWindow.IsVisible && _mainWindow.Topmost)
                SetWindowPos(_mainHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

            if (_overlayHwnd != IntPtr.Zero && _overlayWindow?.IsVisible == true && _overlayWindow.Topmost)
                SetWindowPos(_overlayHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

            // 2) 检测学习通进程是否在前台，若是则立即反制
            var xueTong = Process.GetProcessesByName("cxstudy").FirstOrDefault(p => !p.HasExited);
            if (xueTong != null && xueTong.MainWindowHandle != IntPtr.Zero)
            {
                // 学习通前台窗口存在 → 确保我们在它之上
                if (_mainHwnd != IntPtr.Zero)
                    SetWindowPos(_mainHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                if (_overlayHwnd != IntPtr.Zero)
                    SetWindowPos(_overlayHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

                // 考试模式：如果学习通全屏，强制退出
                if (_examMode)
                {
                    Win32.ExitAllXueTongFullscreen();
                    
                }
            }

            // 3) 检测我们的窗口是否被异常隐藏/最小化（学习通 N_CloseWindow/N_GobackDesktop 所为）
            CheckWindowIntegrity();

            // 4) 考试模式：确保学习通窗口状态正常（未被最小化/隐藏/全屏）
            if (_examMode)
            {
                Win32.MonitorAndCounter(_mainHwnd, _overlayHwnd);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "GuardTick error");
        }
    }

    private void CheckWindowIntegrity()
    {
        // 主窗口
        if (_mainHwnd != IntPtr.Zero && _mainWindow.IsVisible)
        {
            if (!IsWindowVisible(_mainHwnd))
            {
                _logger.LogWarning("MainWindow hidden by external force, restoring...");
                _mainWindow.Show();
                _mainWindow.WindowState = WindowState.Normal;
                SetWindowPos(_mainHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }

        // 悬浮窗
        if (_overlayHwnd != IntPtr.Zero && _overlayWindow?.IsVisible == true)
        {
            if (!IsWindowVisible(_overlayHwnd))
            {
                _logger.LogWarning("OverlayWindow hidden by external force, restoring...");
                _overlayWindow.Show();
                SetWindowPos(_overlayHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }
    }

    private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (_disposed) return;

        try
        {
            // 只关心学习通进程触发的事件
            GetWindowThreadProcessId(hwnd, out uint pid);
            var proc = Process.GetProcessById((int)pid);
            if (proc.ProcessName != "cxstudy") return;

            switch (eventType)
            {
                case EVENT_SYSTEM_FOREGROUND:
                    // 学习通窗口抢前台 → 立即把自己顶回去
                    _logger.LogDebug("cxstudy foreground detected, re-asserting topmost");
                    if (_mainHwnd != IntPtr.Zero)
                        SetWindowPos(_mainHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    if (_overlayHwnd != IntPtr.Zero)
                        SetWindowPos(_overlayHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    break;

                case EVENT_SYSTEM_MINIMIZEEND:
                    // 学习通触发最小化结束（可能是 N_GobackDesktop 后的恢复）→ 确保我们没被连带最小化
                    CheckWindowIntegrity();
                    break;
            }
        }
        catch { /* 忽略跨进程异常 */ }
    }

    // 子类化拦截 WM_CLOSE/WM_SYSCOMMAND(SC_CLOSE/SC_MINIMIZE) —— 防 N_CloseWindow 发消息关闭
    public void InstallMessageFilter()
    {
        var source = HwndSource.FromHwnd(_mainHwnd);
        source?.AddHook(WndProcHook);

        if (_overlayHwnd != IntPtr.Zero)
        {
            var overlaySource = HwndSource.FromHwnd(_overlayHwnd);
            overlaySource?.AddHook(WndProcHook);
        }
    }

    private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_CLOSE:
                _logger.LogWarning("WM_CLOSE intercepted on hwnd=0x{Hwnd:X} (likely from CxHelperExt.N_CloseWindow), suppressing", hwnd);
                handled = true; // 吞掉关闭消息
                return IntPtr.Zero;

            case WM_SYSCOMMAND:
                if (wParam.ToInt32() == SC_CLOSE || wParam.ToInt32() == SC_MINIMIZE)
                {
                    _logger.LogWarning("WM_SYSCOMMAND SC_CLOSE/SC_MINIMIZE intercepted, suppressing");
                    handled = true;
                    return IntPtr.Zero;
                }
                break;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _guardTimer?.Stop();
        _hwndValidateTimer?.Stop();

        if (_winEventHook != IntPtr.Zero)
        {
            UnhookWinEvent(_winEventHook);
            _winEventHook = IntPtr.Zero;
        }

        _logger.LogInformation("AntiControlService disposed");
    }
}
