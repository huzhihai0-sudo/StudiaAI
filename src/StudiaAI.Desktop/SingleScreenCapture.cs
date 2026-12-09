using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StudiaAI.Core;
using StudiaAI.Ocr;

namespace StudiaAI.Desktop;

/// <summary>
/// 单显示器授权区域捕获：仅在用户手动触发并完成框选后执行一次标准 GDI BitBlt。
/// 若系统拒绝、API 失败或捕获结果为受保护全黑画面，直接抛出 CaptureDeniedException，不尝试任何绕过方式。
/// </summary>
public sealed class SingleScreenCapture : IScreenCapture
{
    public Task<byte[]> CaptureRegionAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // 在 UI 线程弹出框选窗口
        Int32Rect? rect = null;
        Application.Current.Dispatcher.Invoke(() =>
        {
            var selector = new RegionSelectWindow();
            if (selector.ShowDialog() == true)
                rect = selector.SelectedPixelRect;
        });

        if (rect is null)
            throw new OperationCanceledException("用户取消了框选。");

        ct.ThrowIfCancellationRequested();
        return Task.FromResult(CapturePixelsAsPng(rect.Value));
    }

    /// <summary>将低分辨率小截图按 2x 高质量缩放放大，提升视觉模型对小字号与公式的辨识率；纯 WPF 实现，兼容所有 CPU。</summary>
    public static (byte[] Png, int Width, int Height, bool Upscaled) PrepareForVision(byte[] png, bool allowUpscale = true, int minEdgeThreshold = 520)
    {
        using var inMs = new MemoryStream(png);
        var decoder = BitmapDecoder.Create(inMs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];
        int w = frame.PixelWidth;
        int h = frame.PixelHeight;
        if (!allowUpscale || (w >= minEdgeThreshold && h >= minEdgeThreshold) || w <= 0 || h <= 0)
            return (png, w, h, false);

        double scale = Math.Min(2.0, Math.Max(1.5, (double)minEdgeThreshold / Math.Min(w, h)));
        if (w * scale > 2048 || h * scale > 2048)
            scale = Math.Min(2048.0 / w, 2048.0 / h);
        if (scale <= 1.05) return (png, w, h, false);

        var transformed = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(transformed));
        using var outMs = new MemoryStream();
        encoder.Save(outMs);
        return (outMs.ToArray(), transformed.PixelWidth, transformed.PixelHeight, true);
    }

    /// <summary>将剪贴板或内存中的 BitmapSource 编码为 PNG 字节数组。</summary>
    public static byte[] EncodeBitmapSourceToPng(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    static byte[] CapturePixelsAsPng(Int32Rect r)
    {
        IntPtr screenDc = IntPtr.Zero;
        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldObj = IntPtr.Zero;

        try
        {
            screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
                throw new CaptureDeniedException("无法获取屏幕设备上下文，当前环境可能不允许屏幕捕获。");

            memDc = CreateCompatibleDC(screenDc);
            hBitmap = CreateCompatibleBitmap(screenDc, r.Width, r.Height);
            if (memDc == IntPtr.Zero || hBitmap == IntPtr.Zero)
                throw new CaptureDeniedException("创建捕获缓冲区失败。");

            oldObj = SelectObject(memDc, hBitmap);
            if (!BitBlt(memDc, 0, 0, r.Width, r.Height, screenDc, r.X, r.Y, SRCCOPY))
                throw new CaptureDeniedException("系统拒绝了屏幕捕获（BitBlt 失败），已停止。");

            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = r.Width,
                    biHeight = -r.Height, // 负值表示自顶向下
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = BI_RGB
                }
            };

            int stride = r.Width * 4;
            var pixels = new byte[stride * r.Height];
            int scanLines = GetDIBits(memDc, hBitmap, 0, (uint)r.Height, pixels, ref bmi, DIB_RGB_COLORS);
            if (scanLines == 0)
                throw new CaptureDeniedException("无法读取屏幕像素数据。");

            // 检测受保护窗口/DRM/黑屏，绝不尝试绕过
            if (ScreenFrameAnalyzer.IsLikelyProtectedBlackFrame(pixels, r.Width, r.Height))
                throw new CaptureDeniedException("检测到受保护画面或全黑图像（当前环境不允许读取），已停止。");

            var bmp = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return ms.ToArray();
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, oldObj);
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    const int SRCCOPY = 0x00CC0020;
    const uint BI_RGB = 0;
    const uint DIB_RGB_COLORS = 0;

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, int rop);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint start, uint cLines, [Out] byte[] lpvBits, ref BITMAPINFO lpbi, uint usage);

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }
}
