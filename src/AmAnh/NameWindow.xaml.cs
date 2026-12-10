using System.Windows;

namespace AmAnh;

public partial class NameWindow : Window
{
    private readonly Func<string, bool> _exists;

    public NameWindow(string title, string current, Func<string, bool> exists)
    {
        _exists = exists;
        InitializeComponent();
        Title = title;
        Input.Text = current;
        Input.SelectAll();
    }

    public string PlaylistName => Input.Text.Trim();

    private void Save(object sender, RoutedEventArgs e)
    {
        if (PlaylistName.Length == 0)
            Error.Text = UiText.Get("PlaylistNameRequired");
        else if (_exists(PlaylistName))
            Error.Text = UiText.Get("PlaylistNameExists");
        else
            DialogResult = true;
    }
}
