using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using Microsoft.Win32;

namespace AmAnh;

public partial class MainWindow : Window
{
    private readonly PlaylistStore _store;
    private readonly AppearanceStore _appearance;
    private readonly List<Playlist> _playlists = [];
    private readonly PlaybackQueue _queue = new();
    private readonly DispatcherTimer _timer;
    private readonly CancellationTokenSource _closing = new();
    private CancellationTokenSource? _scan;
    private string[] _folderFiles = [];
    private string[] _playingFiles = [];
    private int _playingView = -1;
    private bool _viewsUpdating;
    private bool _storageReady = true;
    private bool _editingSeek;
    private bool _updatingSeek;
    private bool _paused;
    private bool _active;
    private int _attempt;
    private LibVLC? _vlc;
    private MediaPlayer? _player;
    private Media? _media;
    private EventHandler<EventArgs>? _onEnd;
    private EventHandler<EventArgs>? _onError;
    private string? _current;

    public MainWindow() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AmAnh"))
    {
    }

    internal MainWindow(string dataFolder)
    {
        _store = new PlaylistStore(dataFolder);
        _appearance = new AppearanceStore(dataFolder);
        var dark = _appearance.LoadDark();
        ((App)Application.Current).ApplyTheme(dark);
        InitializeComponent();
        ThemePicker.SelectedIndex = dark ? 1 : 0;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => UpdatePlayer();
    }

    private void ThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || ThemePicker.SelectedIndex < 0)
            return;
        var dark = ThemePicker.SelectedIndex == 1;
        ((App)Application.Current).ApplyTheme(dark);
        try { _appearance.Save(dark); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError($"Không lưu được giao diện cho lần mở sau: {ex.Message}");
        }
    }

    private void WindowLoaded(object sender, RoutedEventArgs e)
    {
        try { _playlists.AddRange(_store.Load()); }
        catch (Exception ex)
        {
            _storageReady = false;
            ShowError($"Không tải được playlist: {ex.Message}");
        }
        RefreshViews(0);
        try
        {
            Core.Initialize();
            _vlc = new LibVLC("--no-video-title-show", "--no-metadata-network-access", "--no-media-library");
            _player = new MediaPlayer(_vlc) { EnableHardwareDecoding = true, Volume = (int)Volume.Value };
            Video.MediaPlayer = _player;
            _timer.Start();
        }
        catch (Exception ex)
        {
            ShowError($"Không khởi động được LibVLC: {ex.Message}");
            PlayButton.IsEnabled = PauseButton.IsEnabled = PreviousButton.IsEnabled = NextButton.IsEnabled = false;
        }
    }

    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        _closing.Cancel();
        _timer.Stop();
        StopCurrent();
        Video.MediaPlayer = null;
        _player?.Dispose();
        _vlc?.Dispose();
    }

    private async void OpenFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Chọn thư mục chứa MP3 và MP4" };
        if (dialog.ShowDialog(this) == true)
            await LoadFolderAsync(dialog.FolderName);
    }

    internal async Task LoadFolderAsync(string folder)
    {
        _scan?.Cancel();
        using var scan = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _scan = scan;
        Status.Text = "Đang quét thư mục…";
        try
        {
            var files = await MediaLibrary.ScanAsync(folder, scan.Token);
            scan.Token.ThrowIfCancellationRequested();
            _folderFiles = files;
            RefreshViews(0);
            UpdatePlayingView(0, _folderFiles);
            Status.Text = _folderFiles.Length == 0 ? "Thư mục không có tệp MP3 hoặc MP4." :
                $"{_folderFiles.Length} tệp trong {folder}";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Status.Text = "Quét thư mục thất bại.";
            ShowError($"Không mở được thư mục: {ex.Message}");
        }
        finally
        {
            if (_scan == scan)
                _scan = null;
        }
    }

    private Playlist? SelectedPlaylist => Views.SelectedIndex > 0 ? _playlists[Views.SelectedIndex - 1] : null;
    private string[] ViewedFiles => SelectedPlaylist?.Files ?? _folderFiles;

    private void RefreshViews(int index, int row = -1)
    {
        _viewsUpdating = true;
        Views.ItemsSource = new[] { "Tệp trong thư mục" }.Concat(_playlists.Select(list => list.Name)).ToArray();
        Views.SelectedIndex = index;
        _viewsUpdating = false;
        RefreshFiles(row);
    }

    private void ViewChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && !_viewsUpdating)
            RefreshFiles();
    }

    private void RefreshFiles(int row = -1)
    {
        Files.ItemsSource = ViewedFiles.Select(path => new MediaItem(path)).ToArray();
        Files.SelectedIndex = row >= 0 && row < Files.Items.Count ? row : -1;
        AddFilesButton.IsEnabled = RenameButton.IsEnabled = DeleteButton.IsEnabled =
            RemoveButton.IsEnabled = UpButton.IsEnabled = DownButton.IsEnabled = SelectedPlaylist is not null;
    }

    private void CreatePlaylist(object sender, RoutedEventArgs e)
    {
        var name = AskName("Tạo playlist");
        if (name is not null)
            SaveLists([.. _playlists, new(name, [])], _playlists.Count + 1);
    }

    private void RenamePlaylist(object sender, RoutedEventArgs e)
    {
        if (SelectedPlaylist is not { } list)
            return;
        var name = AskName("Đổi tên playlist", list);
        if (name is not null && name != list.Name)
            ReplacePlaylist(list with { Name = name }, Files.SelectedIndex);
    }

    private string? AskName(string title, Playlist? renamed = null)
    {
        var dialog = new NameWindow(title, renamed?.Name ?? "", name =>
            _playlists.Any(list => !ReferenceEquals(list, renamed) &&
                                  list.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)));
        dialog.Owner = this;
        return dialog.ShowDialog() == true ? dialog.PlaylistName : null;
    }

    private void DeletePlaylist(object sender, RoutedEventArgs e)
    {
        if (SelectedPlaylist is not { } list ||
            MessageBox.Show(this, $"Xóa playlist “{list.Name}”?", "Xóa playlist",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        var deletedView = Views.SelectedIndex;
        if (SaveLists(_playlists.Where(item => !ReferenceEquals(item, list)).ToArray(), 0))
        {
            if (_playingView == deletedView)
            {
                _playingView = -1;
                _playingFiles = [];
                _queue.Reset(0);
            }
            else if (_playingView > deletedView)
                _playingView--;
        }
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
            ReplacePlaylist(list with { Files = files }, list.Files.Length);
        }
    }

    private void RemoveFile(object sender, RoutedEventArgs e)
    {
        var row = Files.SelectedIndex;
        if (SelectedPlaylist is not { } list || row < 0)
            return;
        var files = list.Files.Where((_, index) => index != row).ToArray();
        ReplacePlaylist(list with { Files = files }, Math.Min(row, files.Length - 1));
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
        ReplacePlaylist(list with { Files = files }, target);
    }

    private void ReplacePlaylist(Playlist replacement, int row)
    {
        var view = Views.SelectedIndex;
        var lists = _playlists.ToArray();
        lists[view - 1] = replacement;
        if (SaveLists(lists, view, row))
            UpdatePlayingView(view, replacement.Files);
    }

    internal bool SaveLists(Playlist[] lists, int view, int row = -1)
    {
        if (!_storageReady)
        {
            ShowError("Không thể lưu vì dữ liệu playlist chưa tải được. Khôi phục playlists.json rồi mở lại ứng dụng.");
            return false;
        }
        try { _store.Save(lists); }
        catch (Exception ex)
        {
            ShowError($"Không lưu được playlist: {ex.Message}");
            return false;
        }
        _playlists.Clear();
        _playlists.AddRange(lists);
        RefreshViews(view, row);
        return true;
    }

    private void UpdatePlayingView(int view, string[] files)
    {
        if (_playingView != view || _playingFiles.SequenceEqual(files, StringComparer.OrdinalIgnoreCase))
            return;
        _playingFiles = files;
        _queue.Reset(files.Length, Array.FindIndex(files, file =>
            string.Equals(file, _current, StringComparison.OrdinalIgnoreCase)));
    }

    private void OpenExport(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new ExportWindow(MediaExporter.Discover(), (Files.SelectedItem as MediaItem)?.Path ?? _current,
                source => _active && string.Equals(source, _current, StringComparison.OrdinalIgnoreCase) && _player!.Time >= 0
                    ? TimeSpan.FromMilliseconds(_player.Time) : null) { Owner = this };
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Cắt và xuất", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void MediaDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject origin &&
            ItemsControl.ContainerFromElement(Files, origin) is ListBoxItem item)
            StartFromView(Files.ItemContainerGenerator.IndexFromContainer(item));
    }

    private void MediaKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Files.SelectedIndex >= 0)
        {
            StartFromView(Files.SelectedIndex);
            e.Handled = true;
        }
    }

    internal void StartFromView(int row)
    {
        if (_player is null || ViewedFiles.Length == 0)
            return;
        if (_playingView != Views.SelectedIndex ||
            !_playingFiles.SequenceEqual(ViewedFiles, StringComparer.OrdinalIgnoreCase))
        {
            _playingView = Views.SelectedIndex;
            _playingFiles = ViewedFiles;
            _queue.Reset(_playingFiles.Length);
        }
        ClearError();
        if (row >= 0)
            _queue.Select(row);
        Advance(row >= 0 ? row : _queue.Next(), NewAttemptSet());
    }

    private void Play(object sender, RoutedEventArgs e)
    {
        if (_active && (Files.SelectedIndex < 0 ||
                        _playingView == Views.SelectedIndex && _queue.Current == Files.SelectedIndex))
        {
            if (_paused)
            {
                _player!.SetPause(false);
                _paused = false;
                Status.Text = $"Đang phát · {Path.GetFileName(_current)}";
            }
            return;
        }
        StartFromView(Files.SelectedIndex);
    }

    private void Pause(object sender, RoutedEventArgs e)
    {
        if (!_active)
            return;
        _player!.SetPause(true);
        _paused = true;
        Status.Text = $"Tạm dừng · {Path.GetFileName(_current)}";
    }

    private void Next(object sender, RoutedEventArgs e)
    {
        if (_player is null)
            return;
        if (_playingView < 0)
            StartFromView(Files.SelectedIndex);
        else
        {
            var next = _queue.Next();
            if (next >= 0)
            {
                ClearError();
                Advance(next, NewAttemptSet());
            }
        }
    }

    private void Previous(object sender, RoutedEventArgs e)
    {
        if (_player is null)
            return;
        var previous = _queue.Previous();
        if (previous < 0)
            return;
        ClearError();
        Advance(previous, NewAttemptSet(), backwards: true);
    }

    private void ShuffleChanged(object sender, RoutedEventArgs e) => _queue.SetShuffle(Shuffle.IsChecked == true);

    private static HashSet<string> NewAttemptSet() => new(StringComparer.OrdinalIgnoreCase);

    private void Advance(int index, HashSet<string> attempted, bool backwards = false)
    {
        StopCurrent();
        // A retry can cross a shuffle boundary. Allow a full new pass to reach untried files.
        var remainingChecks = 2L * _playingFiles.Length;
        while (index >= 0 && remainingChecks-- > 0)
        {
            var path = _playingFiles[index];
            if (!attempted.Add(path))
            {
                index = backwards ? _queue.Previous() : _queue.Next();
                continue;
            }
            if (_playingView == Views.SelectedIndex)
            {
                Files.SelectedIndex = index;
                Files.ScrollIntoView(Files.SelectedItem);
            }
            if (File.Exists(path))
            {
                try
                {
                    StartMedia(path, attempted, backwards);
                    return;
                }
                catch (Exception ex)
                {
                    StopCurrent();
                    ShowError($"Không phát được “{Path.GetFileName(path)}”: {ex.Message}");
                }
            }
            else
                ShowError($"Không tìm thấy “{Path.GetFileName(path)}”. Tệp có thể đã bị di chuyển hoặc xóa.");
            index = backwards ? _queue.Previous() : _queue.Next();
        }
        _current = null;
        Video.Visibility = Visibility.Collapsed;
        TrackCard.Visibility = Visibility.Visible;
        TrackKind.Text = "";
        TrackTitle.Text = "Chưa phát tệp";
        ResetTime();
        Status.Text = attempted.Count > 0 ? "Không còn tệp có thể phát theo hướng này." : "Đã hết danh sách phát.";
    }

    private void StartMedia(string path, HashSet<string> attempted, bool backwards)
    {
        var attempt = _attempt;
        _current = path;
        _active = true;
        _paused = false;
        ResetTime();
        TrackTitle.Text = Path.GetFileNameWithoutExtension(path);
        var video = Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase);
        TrackKind.Text = video ? "Video MP4" : "Nhạc MP3";
        TrackCard.Visibility = video ? Visibility.Collapsed : Visibility.Visible;
        Video.Visibility = video ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = $"Đang phát · {Path.GetFileName(path)}";
        _media = new Media(_vlc!, path, FromType.FromPath);
        _onEnd = (_, _) => Dispatcher.BeginInvoke(() => MediaFinished(attempt, path, attempted, backwards, false));
        _onError = (_, _) => Dispatcher.BeginInvoke(() => MediaFinished(attempt, path, attempted, backwards, true));
        _player!.EndReached += _onEnd;
        _player.EncounteredError += _onError;
        if (!_player.Play(_media))
            throw new IOException("LibVLC không mở được tệp.");
    }

    private void MediaFinished(int attempt, string path, HashSet<string> attempted, bool backwards, bool error)
    {
        if (_closing.IsCancellationRequested || attempt != _attempt)
            return;
        if (error || _player!.Length <= 0)
        {
            ShowError($"Không phát được “{Path.GetFileName(path)}”. Tệp có thể hỏng hoặc không còn truy cập được.");
            Advance(backwards ? _queue.Previous() : _queue.Next(), attempted, backwards);
        }
        else
            Advance(_queue.Next(), NewAttemptSet());
    }

    private void StopCurrent()
    {
        _attempt++;
        if (_player is not null && _media is not null)
        {
            _player.EndReached -= _onEnd;
            _player.EncounteredError -= _onError;
            _player.Stop();
            _media.Dispose();
            _media = null;
        }
        _active = _paused = false;
    }

    private void UpdatePlayer()
    {
        if (!_active || _player is null)
            return;
        var duration = Math.Max(0, _player.Length);
        Total.Text = MediaTime.Format(TimeSpan.FromMilliseconds(duration));
        Seek.IsEnabled = duration > 0 && _player.IsSeekable;
        if (_editingSeek)
            return;
        var time = Math.Clamp(_player.Time, 0, duration);
        _updatingSeek = true;
        Seek.Maximum = Math.Max(1, duration / 1000d);
        Seek.Value = time / 1000d;
        _updatingSeek = false;
        Elapsed.Text = MediaTime.Format(TimeSpan.FromMilliseconds(time));
    }

    private void ResetTime()
    {
        _editingSeek = false;
        Seek.IsEnabled = false;
        _updatingSeek = true;
        Seek.Value = 0;
        Seek.Maximum = 1;
        _updatingSeek = false;
        Elapsed.Text = Total.Text = "00:00:00";
    }

    private void SeekStart(object sender, MouseButtonEventArgs e) => _editingSeek = true;
    private void SeekEnd(object sender, MouseButtonEventArgs e) => CommitSeek();
    private void SeekCaptureLost(object sender, MouseEventArgs e) => CommitSeek();

    private void CommitSeek()
    {
        if (!_editingSeek)
            return;
        _editingSeek = false;
        if (_active && _player!.IsSeekable)
            _player.Time = (long)(Seek.Value * 1000);
    }

    private void SeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSeek || !_active)
            return;
        Elapsed.Text = MediaTime.Format(TimeSpan.FromSeconds(e.NewValue));
        if (!_editingSeek && _player!.IsSeekable)
            _player.Time = (long)(e.NewValue * 1000);
    }

    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_player is not null)
            _player.Volume = (int)e.NewValue;
        if (VolumeText is not null)
            VolumeText.Text = $"{(int)e.NewValue}%";
    }

    private void ShowError(string message)
    {
        PlaybackError.Text = message;
        PlaybackError.Visibility = Visibility.Visible;
    }

    private void ClearError() => PlaybackError.Visibility = Visibility.Collapsed;
}
