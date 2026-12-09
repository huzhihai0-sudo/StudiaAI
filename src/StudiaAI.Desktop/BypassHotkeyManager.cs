using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Extensions.Logging;
using StudiaAI.Bypass.Services;

namespace StudiaAI.Desktop;

/// <summary>
/// 绕过启动热键管理器 - 注册系统级热键 (Ctrl+Alt+Shift+S) 启动学习通绕过服务
/// 与现有 GlobalHotkeyManager (Ctrl+Shift+S/H) 共存
/// </summary>
public sealed class BypassHotkeyManager : IDisposable
{
    private readonly ILogger<BypassHotkeyManager> _logger;
    private readonly XueTongBypassService _bypassService;
    private IntPtr _hwnd = IntPtr.Zero;
    private HwndSource? _hwndSource;
    private const int HOTKEY_ID = 0x9B1D; // 唯一 ID
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const int WM_HOTKEY = 0x0312;
    private bool _registered = false;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public BypassHotkeyManager(
        ILogger<BypassHotkeyManager> logger,
        XueTongBypassService bypassService)
    {
        _logger = logger;
        _bypassService = bypassService;
    }

    /// <summary>
    /// 设置窗口句柄 (WPF 窗口创建后调用)
    /// </summary>
    public void SetWindowHandle(IntPtr hwnd)
    {
        if (_hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(_hwnd, HOTKEY_ID);
            _hwndSource?.RemoveHook(WndProc);
        }

        _hwnd = hwnd;
        if (_hwnd != IntPtr.Zero)
        {
            _hwndSource = HwndSource.FromHwnd(_hwnd);
            _hwndSource?.AddHook(WndProc);
            RegisterStartupHotKey();
        }
    }

    /// <summary>
    /// 注册启动热键: Ctrl + Alt + Shift + S
    /// </summary>
    public void RegisterStartupHotKey()
    {
        if (_hwnd == IntPtr.Zero)
        {
            _logger.LogWarning("窗口句柄为空，无法注册热键");
            return;
        }

        // Ctrl + Alt + Shift + S = 0x0007 | 0x53
        uint modifiers = MOD_CONTROL | MOD_ALT | MOD_SHIFT;
        uint vk = 0x53; // 'S' 键

        if (RegisterHotKey(_hwnd, HOTKEY_ID, modifiers, vk))
        {
            _logger.LogInformation("绕过启动热键注册成功: Ctrl+Alt+Shift+S");
        }
        else
        {
            var error = Marshal.GetLastWin32Error();
            _logger.LogError("绕过启动热键注册失败，错误码: {Error}", error);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
        {
            handled = true;
            _logger.LogInformation("检测到绕过启动热键，触发绕过启动");
            _ = Task.Run(async () =>
            {
                try
                {
                    // 如果学习通未运行，启动它
                    if (!_bypassService.IsRunning)
                    {
                        await _bypassService.StartAsync(CancellationToken.None);
                    }
                    // 显示主窗口
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        var mainWindow = Application.Current.MainWindow;
                        if (mainWindow != null)
                        {
                            mainWindow.Show();
                            mainWindow.WindowState = WindowState.Normal;
                            mainWindow.Activate();
                        }
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "绕过启动热键触发失败");
                }
            });
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(_hwnd, HOTKEY_ID);
            _hwndSource?.RemoveHook(WndProc);
        }
    }
}