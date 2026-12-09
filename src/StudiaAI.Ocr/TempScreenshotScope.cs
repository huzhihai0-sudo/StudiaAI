namespace StudiaAI.Ocr;

/// <summary>
/// 临时截图文件作用域：任务开始时写入，无论成功、失败或取消，在 Dispose 时立即删除。
/// </summary>
public sealed class TempScreenshotScope : IDisposable
{
    public string FilePath { get; }
    bool _disposed;

    TempScreenshotScope(string path) => FilePath = path;

    public static TempScreenshotScope Create(string directory, byte[] pngBytes)
    {
        if (pngBytes is null || pngBytes.Length == 0)
            throw new ArgumentException("截图数据不能为空。", nameof(pngBytes));

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"capture_{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, pngBytes);
        return new TempScreenshotScope(path);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (File.Exists(FilePath)) File.Delete(FilePath);
        }
        catch
        {
            // 最佳努力清理，避免在异常处理路径中覆盖原始异常
        }
    }
}
