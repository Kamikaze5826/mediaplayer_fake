using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace AmAnh;

public partial class PlaylistWindow : Window
{
    private readonly Action<Playlist[], Playlist?, Playlist?> _save;
    private readonly bool _canEdit;
    private Playlist[] _playlists;

    internal PlaylistWindow(Playlist[] playlists, Playlist? current, string? loadError,
        Action<Playlist[], Playlist?, Playlist?> save)
    {
        _playlists = playlists;
        _save = save;
        _canEdit = loadError is null;
        InitializeComponent();
        CreateButton.IsEnabled = _canEdit;
        var index = Array.FindIndex(playlists, playlist => ReferenceEquals(current, playlist));
        RefreshPlaylists(Math.Max(0, index));
        ShowError(loadError);
    }

    internal (Playlist Playlist, int Row)? PlayRequest { get; private set; }

    private Playlist? SelectedPlaylist => Playlists.SelectedItem as Playlist;

    private void RefreshPlaylists(int index, int row = -1)
    {
        Playlists.ItemsSource = _playlists;
        Playlists.SelectedIndex = index < _playlists.Length ? index : -1;
        if (row >= 0 && row < Files.Items.Count)
        {
            Files.SelectedIndex = row;
            Files.ScrollIntoView(Files.SelectedItem);
        }
        UpdateButtons();
    }

    private void PlaylistChanged(object sender, SelectionChangedEventArgs e)
    {
        Files.ItemsSource = SelectedPlaylist?.Files.Select(path => new MediaItem(path)).ToArray();
        UpdateButtons();
    }

    private void FileChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        var list = SelectedPlaylist;
        var count = Files.Items.Count;
        var row = Files.SelectedIndex;
        AddFilesButton.IsEnabled = RenameButton.IsEnabled = DeleteButton.IsEnabled = _canEdit && list is not null;
        RemoveButton.IsEnabled = _canEdit && row >= 0;
        UpButton.IsEnabled = _canEdit && row > 0;
        DownButton.IsEnabled = _canEdit && row >= 0 && row + 1 < count;
        PlayButton.IsEnabled = count > 0;
        EmptyFiles.Text = list is null ? "Tạo playlist để thêm nhạc và video." : "Thêm tệp MP3 hoặc MP4 vào playlist này.";
        EmptyFiles.Visibility = count == 0 && _canEdit ? Visibility.Visible : Visibility.Collapsed;
    }

    private string? AskName(string title, Playlist? renamed = null)
    {
        var dialog = new NameWindow(title, renamed?.Name ?? "", name =>
            _playlists.Any(list => !ReferenceEquals(list, renamed) &&
                                  list.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))) { Owner = this };
        return dialog.ShowDialog() == true ? dialog.PlaylistName : null;
    }

    private void CreatePlaylist(object sender, RoutedEventArgs e)
    {
        if (AskName("Tạo playlist") is { } name)
            ChangePlaylist(null, new(name, []));
    }

    private void RenamePlaylist(object sender, RoutedEventArgs e)
    {
        if (SelectedPlaylist is { } list && AskName("Đổi tên playlist", list) is { } name && name != list.Name)
            ChangePlaylist(list, list with { Name = name }, Files.SelectedIndex);
    }

    private void DeletePlaylist(object sender, RoutedEventArgs e)
    {
        if (SelectedPlaylist is { } list &&
            MessageBox.Show(this, $"Xóa playlist “{list.Name}”?", "Xóa playlist",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            ChangePlaylist(list, null);
    }

    private void AddFiles(object sender, RoutedEventArgs e)
    {
        if (SelectedPlaylist is not { } list)
            return;
        var dialog = new OpenFileDialog { Title = "Thêm tệp vào playlist", Filter = "MP3 và MP4|*.mp3;*.mp4", Multiselect = true };
        if (dialog.ShowDialog(this) == true)
        {
            var files = list.Files.Concat(dialog.FileNames.Where(MediaLibrary.Supports))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (!files.SequenceEqual(list.Files, StringComparer.OrdinalIgnoreCase))
                ChangePlaylist(list, list with { Files = files }, list.Files.Length);
        }
    }

    private void RemoveFile(object sender, RoutedEventArgs e)
    {
        var row = Files.SelectedIndex;
        if (SelectedPlaylist is not { } list || row < 0)
            return;
        var files = list.Files.Where((_, index) => index != row).ToArray();
        ChangePlaylist(list, list with { Files = files }, Math.Min(row, files.Length - 1));
    }

    private void MoveFileUp(object sender, RoutedEventArgs e) => MoveFile(-1);
    private void MoveFileDown(object sender, RoutedEventArgs e) => MoveFile(1);

    private void MoveFile(int direction)
    {
        var index = Files.SelectedIndex;
        var target = index + direction;
        if (SelectedPlaylist is not { } list || index < 0 || target < 0 || target >= list.Files.Length)
            return;
        var files = list.Files.ToArray();
        (files[index], files[target]) = (files[target], files[index]);
        ChangePlaylist(list, list with { Files = files }, target);
    }

    private void ChangePlaylist(Playlist? previous, Playlist? replacement, int row = -1)
    {
        var lists = _playlists.ToList();
        var index = Playlists.SelectedIndex;
        if (previous is null && replacement is not null)
        {
            index = lists.Count;
            lists.Add(replacement);
        }
        else if (replacement is null)
        {
            lists.RemoveAt(index);
            index = Math.Min(index, lists.Count - 1);
        }
        else
            lists[index] = replacement;

        var updated = lists.ToArray();
        try { _save(updated, previous, replacement); }
        catch (Exception ex)
        {
            ShowError($"Không lưu được playlist: {ex.Message}");
            return;
        }
        _playlists = updated;
        RefreshPlaylists(index, row);
        ShowError(null);
    }

    private void ShowError(string? message)
    {
        Error.Text = message;
        Error.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Play(object sender, RoutedEventArgs e) => RequestPlayback(Files.SelectedIndex);

    private void FileDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject origin &&
            ItemsControl.ContainerFromElement(Files, origin) is ListBoxItem item)
            RequestPlayback(Files.ItemContainerGenerator.IndexFromContainer(item));
    }

    private void FileKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Files.SelectedIndex >= 0)
        {
            e.Handled = true;
            RequestPlayback(Files.SelectedIndex);
        }
    }

    private void RequestPlayback(int row)
    {
        if (SelectedPlaylist is not { Files.Length: > 0 } list)
            return;
        PlayRequest = (list, row);
        DialogResult = true;
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => DialogResult = false;
}
