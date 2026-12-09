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
