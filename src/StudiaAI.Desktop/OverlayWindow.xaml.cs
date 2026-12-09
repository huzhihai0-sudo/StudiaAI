using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace StudiaAI.Desktop;

public partial class OverlayWindow : Window
{
    // Win32 constants
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLongPtr(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, int dwAffinity);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    double _expandedHeight = 420; bool _folded;
    private System.Windows.Threading.DispatcherTimer? _topmostGuard;
    public event Action? OcrRequested;

    public OverlayWindow() { InitializeComponent(); SnapToWorkArea(); }

    // 多显示器/DPI:WPF 使用 DIP,PerMonitorV2 由 manifest 声明;这里保证窗口位置落在可见工作区内。
    void SnapToWorkArea()
    {
        var wa = SystemParameters.WorkArea;
        Left = Math.Max(wa.Left, wa.Right - Width - 20); Top = Math.Max(wa.Top, wa.Top + 40);
    }
    public void ShowText(string text) { ContentBox.Text = text; if (!IsVisible) Show(); }
    public string CurrentText => ContentBox.Text;

    void Ocr_Click(object s, RoutedEventArgs e) => OcrRequested?.Invoke();
    void Header_Drag(object s, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left) { try { DragMove(); } catch { } KeepOnScreen(); } }
    void KeepOnScreen()
    {
        var vl = SystemParameters.VirtualScreenLeft; var vt = SystemParameters.VirtualScreenTop;
        var vr = vl + SystemParameters.VirtualScreenWidth; var vb = vt + SystemParameters.VirtualScreenHeight;
        if (Left + 60 > vr) Left = vr - 60; if (Top + 30 > vb) Top = vb - 30; if (Left + Width < vl + 60) Left = vl + 60 - Width; if (Top < vt) Top = vt;
    }
    void Copy_Click(object s, RoutedEventArgs e) { try { Clipboard.SetText(ContentBox.Text); } catch (Exception ex) { ContentBox.Text += $"\n(复制失败: {ex.Message})"; } }
    void Fold_Click(object s, RoutedEventArgs e)
    {
        _folded = !_folded;
        if (_folded) { _expandedHeight = Height; Body.Visibility = Visibility.Collapsed; Height = 56; MinHeight = 40; FoldBtn.Content = "+"; }
        else { Body.Visibility = Visibility.Visible; Height = _expandedHeight; MinHeight = 60; FoldBtn.Content = "–"; }
    }
    void Close_Click(object s, RoutedEventArgs e) => Hide();
    void Opacity_Changed(object s, RoutedPropertyChangedEventArgs<double> e) { if (Root != null) Root.Opacity = e.NewValue; }  // 下限0.5,保证文字可读
    void Font_Changed(object s, RoutedPropertyChangedEventArgs<double> e) { if (Content != null) ContentBox.FontSize = e.NewValue; }
    void Top_Click(object s, RoutedEventArgs e) => Topmost = TopChk.IsChecked == true;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        // 1) Extended styles: TOOLWINDOW + NOACTIVATE (LAYERED already set by WPF AllowsTransparency)
        int exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, exStyle);

        // 2) Exclude from screen capture / thumbnails / recording (Win10 1903+)
        try { SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE); } catch { }

        // 3) Force topmost once
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void StartTopmostGuard()
    {
        _topmostGuard = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _topmostGuard.Tick += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero && Topmost)
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        };
        _topmostGuard.Start();
    }

    public void StopTopmostGuard() => _topmostGuard?.Stop();
}
