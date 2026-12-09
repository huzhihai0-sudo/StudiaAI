using System.Windows;
using System.Windows.Input;
namespace StudiaAI.Desktop;

public partial class OverlayWindow : Window
{
    double _expandedHeight = 420; bool _folded;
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
}
