using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace StudiaAI.Desktop;

/// <summary>
/// 封装 Windows 全局热键（RegisterHotKey），用于在普通全屏页面中无需切屏触发 OCR 或显隐悬浮窗。
/// </summary>
public sealed class GlobalHotkeyManager : IDisposable
{
    const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_NOREPEAT = 0x4000;

    readonly IntPtr _hwnd;
    readonly HwndSource _source;
    readonly Dictionary<int, Action> _handlers = new();
    int _nextId = 9000;
    bool _disposed;

    public GlobalHotkeyManager(Window window)
    {
        _hwnd = new WindowInteropHelper(window).EnsureHandle();
        _source = HwndSource.FromHwnd(_hwnd) ?? throw new InvalidOperationException("无法获取窗口句柄以注册全局快捷键。");
        _source.AddHook(WndProc);
    }

    public bool TryRegister(uint modifiers, uint virtualKey, Action callback)
    {
        int id = _nextId++;
        if (!RegisterHotKey(_hwnd, id, modifiers | MOD_NOREPEAT, virtualKey))
            return false;
        _handlers[id] = callback;
        return true;
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _handlers.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            action();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var id in _handlers.Keys) UnregisterHotKey(_hwnd, id);
        _handlers.Clear();
        _source.RemoveHook(WndProc);
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
