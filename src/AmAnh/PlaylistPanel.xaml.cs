using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace AmAnh;

public partial class PlaylistPanel : UserControl
{
    private readonly Action<Playlist[], Playlist?, Playlist?> _save;
    private readonly Action<Playlist, int> _play;
    private readonly bool _canEdit;
    private Playlist[] _playlists;

    internal PlaylistPanel(Playlist[] playlists, string? loadError,
        Action<Playlist[], Playlist?, Playlist?> save, Action<Playlist, int> play)
    {
        _playlists = playlists;
        _save = save;
        _play = play;
        _canEdit = loadError is null;
        InitializeComponent();
        CreateButton.IsEnabled = _canEdit;
        RefreshPlaylists();
        ShowError(loadError);
    }

    internal Playlist? OpenedPlaylist { get; private set; }
    internal IReadOnlyList<Playlist> SavedPlaylists => _playlists;
    internal int SelectedTrackIndex => Files.SelectedIndex;
    internal MediaItem? SelectedTrack => Files.SelectedItem as MediaItem;
    internal event EventHandler? TrackSelectionChanged;

    internal Playlist? FindPlaylist(string? name) => _playlists.FirstOrDefault(playlist =>
        string.Equals(playlist.Name, name, StringComparison.CurrentCultureIgnoreCase));

    private void RefreshPlaylists()
    {
        Playlists.ItemsSource = _playlists;
        EmptyPlaylists.Visibility = _canEdit && _playlists.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ShowIndex()
    {
        OpenedPlaylist = null;
        Files.ItemsSource = null;
        PlaylistTracks.Visibility = Visibility.Collapsed;
        PlaylistIndex.Visibility = Visibility.Visible;
        TrackSelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void SelectPlayingTrack(Playlist playlist, int row)
    {
        if (!ReferenceEquals(OpenedPlaylist, playlist) || row < 0 || row >= Files.Items.Count)
            return;
        Files.SelectedIndex = row;
        Files.ScrollIntoView(Files.SelectedItem);
    }

    private void OpenPlaylist(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Playlist playlist })
        {
            ShowTracks(playlist);
            BackButton.Focus();
        }
    }

    private void GoBack(object sender, RoutedEventArgs e)
    {
        ShowIndex();
        CreateButton.Focus();
    }

    private void ShowTracks(Playlist playlist, int row = -1)
    {
        OpenedPlaylist = playlist;
        PlaylistTitle.Text = playlist.Name;
        Files.ItemsSource = playlist.Files.Select(path => new MediaItem(path)).ToArray();
        SelectPlayingTrack(playlist, row);
        PlaylistIndex.Visibility = Visibility.Collapsed;
        PlaylistTracks.Visibility = Visibility.Visible;
        UpdateButtons();
        TrackSelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void FileChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateButtons();
        TrackSelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateButtons()
    {
        var count = Files.Items.Count;
        var row = Files.SelectedIndex;
        AddFilesButton.IsEnabled = RenameButton.IsEnabled = DeleteButton.IsEnabled = _canEdit && OpenedPlaylist is not null;
        RemoveButton.IsEnabled = _canEdit && row >= 0;
        UpButton.IsEnabled = _canEdit && row > 0;
        DownButton.IsEnabled = _canEdit && row >= 0 && row + 1 < count;
        EmptyFiles.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private string? AskName(string title, Playlist? renamed = null)
    {
        var dialog = new NameWindow(title, renamed?.Name ?? "", name =>
            _playlists.Any(list => !ReferenceEquals(list, renamed) &&
                                  list.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))) { Owner = Window.GetWindow(this) };
        return dialog.ShowDialog() == true ? dialog.PlaylistName : null;
    }

    private void CreatePlaylist(object sender, RoutedEventArgs e)
    {
        if (AskName(UiText.Get("CreatePlaylist")) is { } name)
            ChangePlaylist(null, new(name, []));
    }

    private void RenamePlaylist(object sender, RoutedEventArgs e)
    {
        if (OpenedPlaylist is { } list && AskName(UiText.Get("RenamePlaylist"), list) is { } name && name != list.Name)
            ChangePlaylist(list, list with { Name = name }, Files.SelectedIndex);
    }

    private void DeletePlaylist(object sender, RoutedEventArgs e)
    {
        if (OpenedPlaylist is { } list &&
            MessageBox.Show(Window.GetWindow(this), UiText.Format("DeletePlaylistPrompt", list.Name), UiText.Get("DeletePlaylist"),
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            ChangePlaylist(list, null);
    }

    private void AddFiles(object sender, RoutedEventArgs e)
    {
        if (OpenedPlaylist is not { } list)
            return;
        var dialog = new OpenFileDialog { Title = UiText.Get("AddFilesToPlaylist"), Filter = UiText.Get("SourceFilter"), Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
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
        if (OpenedPlaylist is not { } list || row < 0)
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
        if (OpenedPlaylist is not { } list || index < 0 || target < 0 || target >= list.Files.Length)
            return;
        var files = list.Files.ToArray();
        (files[index], files[target]) = (files[target], files[index]);
        ChangePlaylist(list, list with { Files = files }, target);
    }

    private void ChangePlaylist(Playlist? previous, Playlist? replacement, int row = -1)
    {
        var lists = _playlists.ToList();
        var index = lists.FindIndex(list => ReferenceEquals(list, previous));
        if (index < 0 && replacement is not null)
            lists.Add(replacement);
        else if (replacement is null)
            lists.RemoveAt(index);
        else
            lists[index] = replacement;

        var updated = lists.ToArray();
        try { _save(updated, previous, replacement); }
        catch (Exception ex)
        {
            ShowError(UiText.Format("PlaylistSaveError", ex.Message));
            return;
        }
        _playlists = updated;
        RefreshPlaylists();
        if (replacement is null)
            ShowIndex();
        else
            ShowTracks(replacement, row);
        ShowError(null);
    }

    private void ShowError(string? message)
    {
        Error.Text = message;
        Error.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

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
        if (OpenedPlaylist is { Files.Length: > 0 } list)
            _play(list, row);
    }
}
