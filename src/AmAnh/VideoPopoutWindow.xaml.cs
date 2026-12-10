using System.Windows;

namespace AmAnh;

public partial class VideoPopoutWindow : Window
{
    public VideoPopoutWindow()
    {
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        Left = Math.Max(workArea.Left, workArea.Right - Width - 16);
        Top = Math.Max(workArea.Top, workArea.Bottom - Height - 16);
    }

    private void KeepResizable(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            WindowState = WindowState.Normal;
    }
}
