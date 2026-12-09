namespace StudiaAI.Bypass.Native;

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal static class Win32
{
    public const int GWL_STYLE = -16;
    public const int WS_VISIBLE = 0x10000000;
    public const uint WS_POPUP = 0x80000000;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_FRAMECHANGED = 0x0020;
    public const uint SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr hObject);

    [DllImport("psapi.dll", SetLastError = true)]
    public static extern uint GetModuleFileNameEx(IntPtr hProcess, IntPtr hModule, StringBuilder lpBaseName, uint nSize);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    public const int SW_HIDE = 0;
    public const int SW_SHOW = 5;
    public const int SW_RESTORE = 9;

    /// <summary>
    /// 强制窗口退出全屏（移除 WS_POPUP | WS_VISIBLE 组合导致的全屏状态）
    /// </summary>
    public static bool ExitFullscreen(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        var style = GetWindowLong(hWnd, GWL_STYLE);
        // 移除 WS_POPUP，恢复 WS_OVERLAPPEDWINDOW
        long styleLong = style & ~WS_POPUP;
        int newStyle = (int)(styleLong | 0x00CF0000); // WS_OVERLAPPEDWINDOW
        if (SetWindowLong(hWnd, GWL_STYLE, newStyle) == 0) return false;
        // 刷新窗口
        return SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
    }

    /// <summary>
    /// 枚举所有学习通窗口并退出全屏
    /// </summary>
    public static void ExitAllXueTongFullscreen()
    {
        foreach (var proc in Process.GetProcessesByName("cxstudy"))
        {
            if (proc.MainWindowHandle != IntPtr.Zero)
                ExitFullscreen(proc.MainWindowHandle);

            try
            {
                foreach (ProcessThread thread in proc.Threads)
                {
                    EnumThreadWindows((uint)thread.Id, (hWnd, lParam) =>
                    {
                        ExitFullscreen(hWnd);
                        return 1;
                    }, IntPtr.Zero);
                }
            }
            catch { }
        }
    }

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint dwThreadId, EnumThreadDelegate lpfn, IntPtr lParam);

    private delegate int EnumThreadDelegate(IntPtr hWnd, IntPtr lParam);
}