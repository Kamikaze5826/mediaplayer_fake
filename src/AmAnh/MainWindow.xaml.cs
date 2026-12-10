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
    private Playlist[] _playlists = [];
    private string? _playlistLoadError;
    private readonly PlaybackQueue _queue = new();
    private readonly DispatcherTimer _timer;
    private readonly CancellationTokenSource _closing = new();
    private CancellationTokenSource? _scan;
    private string[] _folderFiles = [];
    private string[] _playingFiles = [];
    private Playlist? _playingPlaylist;
    private bool _editingSeek;
    private bool _updatingSeek;
    private bool _paused;
    private bool _active;
    private bool _fullscreen;
    private WindowState _windowStateBeforeFullscreen;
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
        try { _playlists = _store.Load(); }
        catch (Exception ex)
        {
            _playlistLoadError = $"Không tải được playlist: {ex.Message}";
        }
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
            Files.ItemsSource = files.Select(path => new MediaItem(path)).ToArray();
            if (_playingPlaylist is null && (_active || _playingFiles.Length > 0))
                UpdatePlaybackFiles(files);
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

    private void OpenPlaylists(object sender, RoutedEventArgs e)
    {
        var dialog = new PlaylistWindow(_playlists, _playingPlaylist, _playlistLoadError, SavePlaylists) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.PlayRequest is { } request)
            StartPlayback(request.Playlist, request.Row);
    }

    private void SavePlaylists(Playlist[] playlists, Playlist? previous, Playlist? replacement)
    {
        _store.Save(playlists);
        _playlists = playlists;
        if (previous is null || !ReferenceEquals(_playingPlaylist, previous))
            return;

        _playingPlaylist = replacement;
        UpdatePlaybackFiles(replacement?.Files ?? []);
        if (_active)
            SetPlaybackStatus(_paused ? "Tạm dừng" : "Đang phát");
    }

    private void UpdatePlaybackFiles(string[] files)
    {
        if (_playingFiles.SequenceEqual(files, StringComparer.OrdinalIgnoreCase))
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
            StartFolder(Files.ItemContainerGenerator.IndexFromContainer(item));
    }

    private void MediaKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Files.SelectedIndex >= 0)
        {
            StartFolder(Files.SelectedIndex);
            e.Handled = true;
        }
    }

    private void FullscreenKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None ||
            !(e.Key == Key.F11 && FullscreenButton.IsEnabled || e.Key == Key.Escape && _fullscreen))
            return;

        e.Handled = true;
        if (!e.IsRepeat)
            SetFullscreen(!_fullscreen);
    }

    private void ToggleFullscreen(object sender, RoutedEventArgs e) => SetFullscreen(!_fullscreen);

    private void SetFullscreen(bool fullscreen)
    {
        if (_fullscreen == fullscreen)
            return;

        _fullscreen = fullscreen;
        if (fullscreen)
        {
            _windowStateBeforeFullscreen = WindowState;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            ResizeMode = ResizeMode.CanResize;
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = _windowStateBeforeFullscreen;
        }

        Header.Visibility = FolderPanel.Visibility = PlaybackControls.Visibility = StatusPanel.Visibility =
            fullscreen ? Visibility.Collapsed : Visibility.Visible;
        FolderColumn.MinWidth = fullscreen ? 0 : 306;
        FolderColumn.Width = fullscreen ? new GridLength(0) : new GridLength(0.9, GridUnitType.Star);
        VideoGap.Width = new GridLength(fullscreen ? 0 : 18);
        PlayerLayout.Margin = fullscreen ? new Thickness(0) : new Thickness(24, 18, 24, 14);
        VideoPanel.CornerRadius = new CornerRadius(fullscreen ? 0 : 18);
        ExitFullscreenButton.Visibility = fullscreen ? Visibility.Visible : Visibility.Collapsed;
        if (fullscreen)
            Focus();
        else
            FullscreenButton.Focus();
    }

    private void SetVideoVisible(bool visible)
    {
        if (!visible)
            SetFullscreen(false);
        Video.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        TrackCard.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        FullscreenButton.IsEnabled = visible;
    }

    private void StartFolder(int row) => StartPlayback(null, row);

    private void StartPlayback(Playlist? playlist, int row)
    {
        var files = playlist?.Files ?? _folderFiles;
        if (_player is null || files.Length == 0)
            return;
        if (!ReferenceEquals(_playingPlaylist, playlist) ||
            !_playingFiles.SequenceEqual(files, StringComparer.OrdinalIgnoreCase))
        {
            _playingPlaylist = playlist;
            _playingFiles = files;
            _queue.Reset(_playingFiles.Length);
        }
        if (playlist is not null)
            Files.SelectedIndex = -1;
        ClearError();
        if (row >= 0)
            _queue.Select(row);
        Advance(row >= 0 ? row : _queue.Next(), NewAttemptSet());
    }

    private void Play(object sender, RoutedEventArgs e)
    {
        if (_active && (Files.SelectedIndex < 0 ||
                        _playingPlaylist is null && _queue.Current == Files.SelectedIndex))
        {
            if (_paused)
            {
                _player!.SetPause(false);
                _paused = false;
                SetPlaybackStatus("Đang phát");
            }
            return;
        }
        StartFolder(Files.SelectedIndex);
    }

    private void Pause(object sender, RoutedEventArgs e)
    {
        if (!_active)
            return;
        _player!.SetPause(true);
        _paused = true;
        SetPlaybackStatus("Tạm dừng");
    }

    private void SetPlaybackStatus(string state)
    {
        var source = _playingPlaylist is { } playlist ? $"Playlist {playlist.Name} · " : "";
        Status.Text = $"{state} · {source}{Path.GetFileName(_current)}";
    }

    private void Next(object sender, RoutedEventArgs e)
    {
        if (_player is null)
            return;
        if (_playingPlaylist is null && _playingFiles.Length == 0)
            StartFolder(Files.SelectedIndex);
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
            if (_playingPlaylist is null)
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
        SetVideoVisible(false);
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
        SetVideoVisible(video);
        SetPlaybackStatus("Đang phát");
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
