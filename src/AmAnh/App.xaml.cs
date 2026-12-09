using System.Windows;

namespace AmAnh;

public partial class App : Application
{
    private bool _dark;

    internal void ApplyTheme(bool dark)
    {
        if (_dark == dark)
            return;
        var theme = dark ? "Dark" : "Light";
        Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"/AmAnh;component/Themes/{theme}.xaml", UriKind.Relative)
        };
        _dark = dark;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        MainWindow ??= new MainWindow();
        MainWindow.Show();
    }
}
