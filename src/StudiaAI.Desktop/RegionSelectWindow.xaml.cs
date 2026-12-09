using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace StudiaAI.Desktop;

/// <summary>单显示器框选遮罩窗口，返回物理像素坐标矩形（取消返回 null）。</summary>
public partial class RegionSelectWindow : Window
{
    Point _start;
    bool _dragging;

    public Int32Rect? SelectedPixelRect { get; private set; }

    public RegionSelectWindow()
    {
        InitializeComponent();
        // 单显示器：直接覆盖主屏
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;
    }

    void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SelectedPixelRect = null;
            DialogResult = false;
            Close();
        }
    }

    void Canvas_RightDown(object sender, MouseButtonEventArgs e)
    {
        SelectedPixelRect = null;
        DialogResult = false;
        Close();
    }

    void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(RootCanvas);
        _dragging = true;
        SelectionRect.Visibility = Visibility.Visible;
        UpdateRect(_start, _start);
        RootCanvas.CaptureMouse();
    }

    void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        UpdateRect(_start, e.GetPosition(RootCanvas));
    }

    void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        RootCanvas.ReleaseMouseCapture();

        var end = e.GetPosition(RootCanvas);
        var x = Math.Min(_start.X, end.X);
        var y = Math.Min(_start.Y, end.Y);
        var w = Math.Abs(end.X - _start.X);
        var h = Math.Abs(end.Y - _start.Y);

        if (w < 8 || h < 8)
        {
            SelectedPixelRect = null;
            DialogResult = false;
            Close();
            return;
        }

        // 将 WPF DIP 坐标转换为物理像素（单屏主显示器 DPI）
        var dpi = VisualTreeHelper.GetDpi(this);
        SelectedPixelRect = new Int32Rect(
            (int)Math.Round(x * dpi.DpiScaleX),
            (int)Math.Round(y * dpi.DpiScaleY),
            Math.Max(1, (int)Math.Round(w * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Round(h * dpi.DpiScaleY)));

        DialogResult = true;
        Close();
    }

    void UpdateRect(Point a, Point b)
    {
        Canvas.SetLeft(SelectionRect, Math.Min(a.X, b.X));
        Canvas.SetTop(SelectionRect, Math.Min(a.Y, b.Y));
        SelectionRect.Width = Math.Abs(b.X - a.X);
        SelectionRect.Height = Math.Abs(b.Y - a.Y);
    }
}
