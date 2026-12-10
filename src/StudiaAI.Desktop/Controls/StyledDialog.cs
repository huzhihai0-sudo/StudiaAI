using System.Windows;
using System.Windows.Controls;

namespace StudiaAI.Desktop.Controls;

/// <summary>
/// 学习通风格自定义弹窗，替代系统 MessageBox
/// </summary>
public class StyledDialog : Window
{
    public new string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public new DialogResult Result { get; private set; } = DialogResult.None;

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register("Title", typeof(string), typeof(StyledDialog), new PropertyMetadata("提示"));

    public static readonly DependencyProperty MessageProperty =
        DependencyProperty.Register(nameof(Message), typeof(string), typeof(StyledDialog), new PropertyMetadata(""));

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public enum DialogResult
    {
        None = 0,
        OK = 1,
        Yes = 2,
        No = 3,
        Cancel = 4
    }

    private StackPanel? _buttonsPanel;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _buttonsPanel = GetTemplateChild("ButtonsPanel") as StackPanel;
        BuildButtons();
    }

    public static DialogResult Show(Window owner, string message, string title = "提示",
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.Information)
    {
        var dialog = new StyledDialog
        {
            Owner = owner,
            Title = title,
            Message = message
        };
        dialog._buttonConfig = (buttons, icon);
        dialog.ShowDialog();
        return dialog.Result;
    }

    private (MessageBoxButton Buttons, MessageBoxImage Icon) _buttonConfig;

    private void BuildButtons()
    {
        if (_buttonsPanel == null) return;
        _buttonsPanel.Children.Clear();

        var (buttons, icon) = _buttonConfig;

        // 根据按钮类型创建
        var btnList = buttons switch
        {
            MessageBoxButton.OK => new[] { ("确定", DialogResult.OK, "DialogButtonPrimary") },
            MessageBoxButton.OKCancel => new[] { ("取消", DialogResult.Cancel, "DialogButtonSecondary"), ("确定", DialogResult.OK, "DialogButtonPrimary") },
            MessageBoxButton.YesNo => new[] { ("否", DialogResult.No, "DialogButtonSecondary"), ("是", DialogResult.Yes, "DialogButtonPrimary") },
            MessageBoxButton.YesNoCancel => new[] { ("取消", DialogResult.Cancel, "DialogButtonSecondary"), ("否", DialogResult.No, "DialogButtonSecondary"), ("是", DialogResult.Yes, "DialogButtonPrimary") },
            _ => new[] { ("确定", DialogResult.OK, "DialogButtonPrimary") }
        };

        foreach (var (text, result, styleKey) in btnList)
        {
            var btn = new Button
            {
                Content = text,
                Style = (Style)FindResource(styleKey),
                Tag = result
            };
            btn.Click += (_, _) =>
            {
                Result = result;
                Close();
            };
            _buttonsPanel.Children.Add(btn);
        }

        // 默认焦点给主按钮
        if (_buttonsPanel.Children.Count > 0)
        {
            (_buttonsPanel.Children[^1] as Button)?.Focus();
        }
    }

    protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Result = DialogResult.Cancel;
            Close();
        }
        else if (e.Key == System.Windows.Input.Key.Enter)
        {
            // Enter 触发默认按钮
            if (_buttonsPanel?.Children.Count > 0)
            {
                var defaultBtn = _buttonsPanel.Children[^1] as Button;
                if (defaultBtn != null)
                {
                    Result = (DialogResult)defaultBtn.Tag;
                    Close();
                }
            }
        }
        base.OnKeyDown(e);
    }
}
