using Avalonia.Controls;
using Avalonia.Input;
using IMV.Common;

namespace IMV.Views;

/// <summary>
/// 作者とライセンスの情報を表示する画面
/// </summary>
public partial class WindowAbout : Window
{
    public WindowAbout()
    {
        InitializeComponent();
        textBox.Text = AboutText.Create();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && !e.Handled)
            Close();
    }
}
