namespace StudiaAI.Bypass.Native;

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public static class Win32
{
    // ===== 窗口样式常量 =====
    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;
    public const int WS_VISIBLE = 0x10000000;
    public const uint WS_POPUP = 0x80000000;
    public const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    public const uint WS_EX_TOOLWINDOW = 0x00000080;
    public const uint WS_EX_NOACTIVATE = 0x08000000;
    public const uint WS_EX_LAYERED = 0x00080000;
    public const uint WS_EX_TRANSPARENT = 0x00000020;
    public const uint WS_EX_TOPMOST = 0x00000008;
    public const int WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020;
    public const uint SWP_SHOWWINDOW = 0x0040;
    public const int SW_HIDE = 0;
    public const int SW_SHOW = 5;
    public const int SW_RESTORE = 9;
    public const int SW_MAXIMIZE = 3;
    public const int SW_MINIMIZE = 6;
    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    public const uint PROCESS_VM_READ = 0x0010;
    public const uint PROCESS_VM_WRITE = 0x0020;
    public const uint PROCESS_VM_OPERATION = 0x0008;
    public const uint MEM_COMMIT = 0x1000;
    public const uint MEM_RESERVE = 0x2000;
    public const uint PAGE_READWRITE = 0x04;
    public const uint PAGE_EXECUTE_READWRITE = 0x40;
    public const int HWND_TOPMOST = -1;
    public const int HWND_NOTOPMOST = -2;
    public const int HWND_TOP = 0;
    public const int HWND_BOTTOM = 1;
    public const uint GW_HWNDNEXT = 2;
    public const uint GW_HWNDPREV = 3;
    public const uint GW_OWNER = 4;
    public const uint GW_CHILD = 5;
    public const uint GW_ENABLEDPOPUP = 6;

    // ===== DllImport =====
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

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

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, int dwAffinity);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetWindowDisplayAffinity(IntPtr hWnd, out int pdwAffinity);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool WindowFromPoint(POINT Point);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool EnumThreadWindows(uint dwThreadId, EnumThreadDelegate lpfn, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPlacement(IntPtr hWnd, [In] ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize, uint flAllocationType, uint flProtect);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize, uint dwFreeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, uint nSize, out uint lpNumberOfBytesWritten);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr CreateRemoteThread(IntPtr hProcess, IntPtr lpThreadAttributes, uint dwStackSize, IntPtr lpStartAddress, IntPtr lpParameter, uint dwCreationFlags, out uint lpThreadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint GetTickCount64();

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public uint length;
        public uint flags;
        public uint showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    public delegate int EnumThreadDelegate(IntPtr hWnd, IntPtr lParam);

    // ===== 1. 强制退出全屏 =====
    public static bool ExitFullscreen(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        var style = GetWindowLong(hWnd, GWL_STYLE);
        long styleLong = style & ~WS_POPUP;
        int newStyle = (int)(styleLong | WS_OVERLAPPEDWINDOW);
        if (SetWindowLong(hWnd, GWL_STYLE, newStyle) == 0) return false;
        return SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
    }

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
                    EnumThreadWindows((uint)thread.Id, (hWnd, lParam) => { ExitFullscreen(hWnd); return 1; }, IntPtr.Zero);
                }
            }
            catch { }
        }
    }

    // ===== 2. 窗口硬化：防截屏/防枚举/防焦点劫持 =====
    public static void HardenWindow(IntPtr hWnd, bool excludeFromCapture = true, bool noActivate = true, bool toolWindow = true)
    {
        if (hWnd == IntPtr.Zero) return;

        // 扩展样式：TOOLWINDOW(不在任务栏/ALT+TAB) + NOACTIVATE(不抢焦点)
        int exStyle = GetWindowLong(hWnd, GWL_EXSTYLE);
        if (toolWindow) exStyle |= (int)WS_EX_TOOLWINDOW;
        if (noActivate) exStyle |= (int)WS_EX_NOACTIVATE;
        SetWindowLong(hWnd, GWL_EXSTYLE, exStyle);

        // 排除截屏/缩略图/录制 (Win10 1903+)
        if (excludeFromCapture)
        {
            try { SetWindowDisplayAffinity(hWnd, WDA_EXCLUDEFROMCAPTURE); } catch { }
        }

        // 强制置顶
        SetWindowPos(hWnd, (IntPtr)HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    // ===== 3. 还原被最小化/隐藏/全屏的学习通窗口 =====
    public static void RestoreXueTongWindows()
    {
        foreach (var proc in Process.GetProcessesByName("cxstudy"))
        {
            try
            {
                if (proc.MainWindowHandle != IntPtr.Zero)
                {
                    var hWnd = proc.MainWindowHandle;
                    if (IsIconic(hWnd)) ShowWindow(hWnd, SW_RESTORE);
                    var placement = new WINDOWPLACEMENT { length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>() };
                    GetWindowPlacement(hWnd, ref placement);
                    if (placement.showCmd == SW_MAXIMIZE || placement.showCmd == SW_MINIMIZE)
                    {
                        placement.showCmd = SW_RESTORE;
                        SetWindowPlacement(hWnd, ref placement);
                    }
                    ExitFullscreen(hWnd);
                    HardenWindow(hWnd, excludeFromCapture: false);
                }

                foreach (ProcessThread thread in proc.Threads)
                {
                    EnumThreadWindows((uint)thread.Id, (hWnd, lParam) =>
                    {
                        if (IsIconic(hWnd)) ShowWindow(hWnd, SW_RESTORE);
                        ExitFullscreen(hWnd);
                        return 1;
                    }, IntPtr.Zero);
                }
            }
            catch { }
        }
    }

    // ===== 4. 保护我方窗口：防被学习通关闭/最小化/隐藏 =====
    public static void ProtectOwnWindows(IntPtr mainHwnd, IntPtr overlayHwnd)
    {
        HardenWindow(mainHwnd);
        HardenWindow(overlayHwnd);
        // 额外：移除系统菜单中的关闭/最小化
        // 注意：这需要子类化窗口过程，这里仅做基础保护
    }

    // ===== 5. 监控并对抗学习通的窗口操作 =====
    public static void MonitorAndCounter(IntPtr mainHwnd, IntPtr overlayHwnd, Action<string>? log = null)
    {
        var hwndsToProtect = new[] { mainHwnd, overlayHwnd };
        foreach (var hWnd in hwndsToProtect)
        {
            if (hWnd == IntPtr.Zero) continue;
            // 确保置顶
            SetWindowPos(hWnd, (IntPtr)HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            // 确保可见
            if (!IsWindowVisible(hWnd)) ShowWindow(hWnd, SW_SHOW);
            // 确保未最小化
            if (IsIconic(hWnd)) ShowWindow(hWnd, SW_RESTORE);
        }
    }

    // ===== 6. 获取进程模块路径（用于验证 cxstudy.exe）=====
    public static string? GetProcessExePath(uint pid)
    {
        var hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProcess == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            GetModuleFileNameEx(hProcess, IntPtr.Zero, sb, (uint)sb.Capacity);
            return sb.ToString();
        }
        finally { CloseHandle(hProcess); }
    }

    // ===== 7. 枚举所有学习通相关窗口 =====
    public static List<IntPtr> EnumerateXueTongWindows()
    {
        var result = new List<IntPtr>();
        foreach (var proc in Process.GetProcessesByName("cxstudy"))
        {
            if (proc.MainWindowHandle != IntPtr.Zero)
                result.Add(proc.MainWindowHandle);
            try
            {
                foreach (ProcessThread thread in proc.Threads)
                {
                    EnumThreadWindows((uint)thread.Id, (hWnd, lParam) =>
                    {
                        result.Add(hWnd);
                        return 1;
                    }, IntPtr.Zero);
                }
            }
            catch { }
        }
        return result;
    }

    // ===== 8. 窗口类名检测 =====
    public static string GetWindowClassName(IntPtr hWnd)
    {
        var sb = new StringBuilder(256);
        GetClassName(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string GetWindowTitle(IntPtr hWnd)
    {
        var sb = new StringBuilder(512);
        GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }
}
