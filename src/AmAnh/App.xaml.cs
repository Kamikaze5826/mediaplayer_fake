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
        var assembly = typeof(App).Assembly.GetName().Name;
        Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"/{assembly};component/Themes/{theme}.xaml", UriKind.Relative)
        };
        _dark = dark;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (MainWindow is null)
        {
            FileAssociations.Register();
            MainWindow = new MainWindow { StartupFile = e.Args.FirstOrDefault() };
        }
        MainWindow.Show();
    }
}
