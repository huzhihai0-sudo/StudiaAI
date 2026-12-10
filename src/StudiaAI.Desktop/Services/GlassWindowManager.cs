using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Extensions.Logging;

namespace StudiaAI.Desktop.Services;

/// <summary>
/// 玻璃/透明窗口管理器：100倍透明效果（跨平台兼容版本）
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class GlassWindowManager : IDisposable
{
    private readonly ILogger<GlassWindowManager> _logger;
    private readonly Window _window;
    private readonly IntPtr _hwnd;
    private readonly HardwareProfile _profile;
    private bool _disposed;
    private WindowCompositionAttribute _currentMaterial = WindowCompositionAttribute.WCA_ACCENT_POLICY;

    // DWM/Win32 常量
    private const int GWL_EXSTYLE = -20;
    private const uint WS_EX_LAYERED = 0x00080000;
    private const uint WS_EX_TRANSPARENT = 0x00000020;
    private const uint WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
    private const int WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const uint DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const uint DWMWA_MICA_EFFECT = 1024;
    private const uint DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    
    private enum SystemBackdropType : uint
    {
        Auto = 0, None = 1, Mica = 2, Acrylic = 3, Transient = 4, Tabbed = 5
    }

    private enum WindowCornerPreference : uint
    {
        Default = 0, Round = 1, RoundSmall = 2, Square = 3
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLongPtr(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("dwmapi.dll", SetLastError = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, uint attr, IntPtr pvAttribute, uint cbAttribute);

    [DllImport("dwmapi.dll", SetLastError = true)]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, int dwAffinity);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS { public int cxLeftWidth, cxRightWidth, cyTopHeight, cyBottomHeight; }

    public GlassWindowManager(ILogger<GlassWindowManager> logger, Window window, HardwareProfile profile)
    {
        _logger = logger;
        _window = window;
        _profile = profile;
        _hwnd = new WindowInteropHelper(window).Handle;
        
        if (_hwnd == IntPtr.Zero)
        {
            window.SourceInitialized += (_, _) => Initialize();
        }
        else
        {
            Initialize();
        }
    }

    private void Initialize()
    {
        try
        {
            ApplyGlassEffect();
            ConfigureLayeredWindow();
            SetupPerPixelAlpha();
            _logger.LogInformation("GlassWindowManager initialized: Material={Material}", _currentMaterial);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Glass initialization failed");
        }
    }

    private void ApplyGlassEffect()
    {
        if (_hwnd == IntPtr.Zero) return;

        // 1. 扩展客户区到整个窗口
        var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
        DwmExtendFrameIntoClientArea(_hwnd, ref margins);

        // 2. 根据系统版本选择最佳材质
        if (_profile.IsWindows11)
        {
            TrySetMica();
        }
        else if (_profile.HasDwm)
        {
            TrySetAcrylic();
        }

        // 3. 圆角偏好
        SetCornerPreference(WindowCornerPreference.Round);

        // 4. 深色模式同步
        SyncDarkMode();
    }

    private void TrySetMica()
    {
        try
        {
            int mica = 1;
            var result = DwmSetWindowAttribute(_hwnd, DWMWA_MICA_EFFECT, new IntPtr(mica), 4);
            
            if (result == 0)
            {
                _currentMaterial = WindowCompositionAttribute.WCA_MICA_EFFECT;
                _logger.LogDebug("Mica effect enabled");
                return;
            }

            int backdrop = (int)SystemBackdropType.Mica;
            result = DwmSetWindowAttribute(_hwnd, DWMWA_SYSTEMBACKDROP_TYPE, new IntPtr(backdrop), 4);
            if (result == 0)
            {
                _currentMaterial = WindowCompositionAttribute.WCA_SYSTEMBACKDROP;
                _logger.LogDebug("SystemBackdrop Mica enabled");
            }
        }
        catch { }
    }

    private void TrySetAcrylic()
    {
        try
        {
            int acrylic = (int)SystemBackdropType.Acrylic;
            var result = DwmSetWindowAttribute(_hwnd, DWMWA_SYSTEMBACKDROP_TYPE, new IntPtr(acrylic), 4);
            
            if (result == 0)
            {
                _currentMaterial = WindowCompositionAttribute.WCA_ACCENT_POLICY;
                _logger.LogDebug("Acrylic blur enabled");
            }
        }
        catch { }
    }

    private void SetCornerPreference(WindowCornerPreference preference)
    {
        try
        {
            int pref = (int)preference;
            DwmSetWindowAttribute(_hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, new IntPtr(pref), 4);
        }
        catch { }
    }

    private void SyncDarkMode()
    {
        try
        {
            // 使用 WPF Color 判断亮度
            var brush = _window.Resources["WindowBrush"] as SolidColorBrush;
            int dark = 0;
            if (brush != null)
            {
                var color = brush.Color;
                // WPF Color: R/G/B 都是 byte (0-255)
                var luminance = (color.R * 0.299 + color.G * 0.587 + color.B * 0.114) / 255.0;
                dark = luminance < 0.5 ? 1 : 0;
            }
            DwmSetWindowAttribute(_hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, new IntPtr(dark), 4);
        }
        catch { }
    }

    private void ConfigureLayeredWindow()
    {
        if (_hwnd == IntPtr.Zero) return;

        int exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        int newStyle = exStyle | (int)WS_EX_LAYERED | (int)WS_EX_NOREDIRECTIONBITMAP;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, newStyle);

        SetLayeredWindowAttributes(_hwnd, 0, 255, 0x00000002); // LWA_ALPHA
    }

    private void SetupPerPixelAlpha()
    {
        SetWindowDisplayAffinity(_hwnd, WDA_EXCLUDEFROMCAPTURE);
    }

    public void SetMaterial(WindowCompositionAttribute material)
    {
        if (_hwnd == IntPtr.Zero) return;

        _currentMaterial = material;

        switch (material)
        {
            case WindowCompositionAttribute.WCA_MICA_EFFECT:
                TrySetMica();
                break;
            case WindowCompositionAttribute.WCA_ACCENT_POLICY:
                TrySetAcrylic();
                break;
            case WindowCompositionAttribute.WCA_SYSTEMBACKDROP:
                int none = (int)SystemBackdropType.None;
                DwmSetWindowAttribute(_hwnd, DWMWA_SYSTEMBACKDROP_TYPE, new IntPtr(none), 4);
                break;
        }

        _logger.LogInformation("Window material changed to {Material}", material);
    }

    public void SetOpacity(double opacity)
    {
        if (_hwnd == IntPtr.Zero) return;
        var alpha = (byte)Math.Clamp(opacity * 255, 0, 255);
        SetLayeredWindowAttributes(_hwnd, 0, alpha, 0x00000002);
    }

    public void SetClickThrough(bool enable)
    {
        if (_hwnd == IntPtr.Zero) return;
        
        int exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        if (enable)
        {
            exStyle |= (int)WS_EX_TRANSPARENT;
        }
        else
        {
            exStyle &= ~(int)WS_EX_TRANSPARENT;
        }
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, exStyle);
    }

    public void OnDpiChanged(double oldDpi, double newDpi)
    {
        var scale = newDpi / 96.0;
        _logger.LogInformation("DPI changed: {Old} -> {New} (scale={Scale})", oldDpi, newDpi, scale);
        
        var margins = new MARGINS 
        { 
            cxLeftWidth = -1, 
            cxRightWidth = -1, 
            cyTopHeight = -1, 
            cyBottomHeight = -1 
        };
        DwmExtendFrameIntoClientArea(_hwnd, ref margins);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_hwnd != IntPtr.Zero)
        {
            try
            {
                SetWindowDisplayAffinity(_hwnd, 0);
                int none = (int)SystemBackdropType.None;
                DwmSetWindowAttribute(_hwnd, DWMWA_SYSTEMBACKDROP_TYPE, new IntPtr(none), 4);
            }
            catch { }
        }

        _logger.LogInformation("GlassWindowManager disposed");
    }
}

public enum WindowCompositionAttribute
{
    WCA_ACCENT_POLICY = 19,
    WCA_MICA_EFFECT = 1024,
    WCA_SYSTEMBACKDROP = 38
}
