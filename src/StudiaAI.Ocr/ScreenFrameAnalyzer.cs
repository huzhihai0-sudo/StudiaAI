namespace StudiaAI.Ocr;

/// <summary>
/// 画面完整性与受保护黑屏检测。
/// 当系统因 DRM / WDA_EXCLUDEFROMCAPTURE / 权限限制返回全黑画面时，识别为被拒，不得尝试绕过。
/// </summary>
public static class ScreenFrameAnalyzer
{
    static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    public static bool IsValidPng(ReadOnlySpan<byte> data)
    {
        if (data.Length < PngSignature.Length + 12) return false;
        return data[..PngSignature.Length].SequenceEqual(PngSignature);
    }

    /// <summary>
    /// 检测 32bpp BGRA 像素缓冲区是否为近乎全黑（常见于受保护窗口或捕获被拒）。
    /// 步长抽样以保证大区域下 CPU 开销极低。
    /// </summary>
    public static bool IsLikelyProtectedBlackFrame(ReadOnlySpan<byte> bgra, int width, int height, double blackRatioThreshold = 0.995)
    {
        if (width <= 0 || height <= 0) return true;
        long expected = (long)width * height * 4;
        if (bgra.Length < expected) return true;

        int stepX = Math.Max(1, width / 128);
        int stepY = Math.Max(1, height / 128);
        long total = 0, dark = 0;

        for (int y = 0; y < height; y += stepY)
        {
            int row = y * width * 4;
            for (int x = 0; x < width; x += stepX)
            {
                int i = row + x * 4;
                byte b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
                total++;
                if (r <= 4 && g <= 4 && b <= 4) dark++;
            }
        }

        return total == 0 || (double)dark / total >= blackRatioThreshold;
    }
}
