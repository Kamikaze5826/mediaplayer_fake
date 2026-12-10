using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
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
    private readonly PlaybackSessionStore _sessionStore;
    private readonly PlaybackSession _loadedSession;
    private PlaybackSession _session;
    private bool _resumePending;
    private PlaylistPanel? _playlistPanel;
    private readonly PlaybackQueue _queue = new();
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _fullscreenControlsTimer;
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
    private double _volumeBeforeMute = 80;
    private int _attempt;
    private LibVLC? _vlc;
    private MediaPlayer? _player;
    private Media? _media;
    private EventHandler<EventArgs>? _onEnd;
    private EventHandler<EventArgs>? _onError;
    private string? _current;

    internal string? StartupFile { get; init; }

    public MainWindow() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AmAnh"))
    {
    }

    internal MainWindow(string dataFolder)
    {
        _store = new PlaylistStore(dataFolder);
        _appearance = new AppearanceStore(dataFolder);
        _sessionStore = new PlaybackSessionStore(dataFolder);
        _loadedSession = _session = _sessionStore.Load();
        var dark = _appearance.LoadDark();
        ((App)Application.Current).ApplyTheme(dark);
        InitializeComponent();
        ThemePicker.SelectedIndex = dark ? 1 : 0;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => UpdatePlayer();
        _fullscreenControlsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _fullscreenControlsTimer.Tick += HideFullscreenControls;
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

    private async void WindowLoaded(object sender, RoutedEventArgs e)
    {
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
            PlayButton.IsEnabled = PreviousButton.IsEnabled = NextButton.IsEnabled = false;
        }

        _resumePending = _player is not null && _session.Track is { } savedTrack &&
            MediaLibrary.Supports(savedTrack) && File.Exists(savedTrack);
        if (StartupFile is { } startupFile && OpenSingleFile(startupFile))
            return;

        if (_session.Folder is { Length: > 0 } folder)
            await LoadFolderAsync(folder);

        if (_closing.IsCancellationRequested || !_resumePending || _session.Track is not { } track)
            return;

        if (_session.Folder is null && _session.PlaylistName is null)
            SetFileList([track], standalone: true);

        Files.SelectedIndex = TrackIndex(_folderFiles, track);
        if (Files.SelectedItem is { } item)
            Files.ScrollIntoView(item);
        TrackKind.Text = "Phát lần gần nhất";
        TrackTitle.Text = Path.GetFileNameWithoutExtension(track);
        Elapsed.Text = MediaTime.Format(TimeSpan.FromTicks(_session.PositionMilliseconds * TimeSpan.TicksPerMillisecond));
        Status.Text = $"Sẵn sàng phát tiếp · {Path.GetFileName(track)}";
    }

    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        _closing.Cancel();
        _timer.Stop();
        _fullscreenControlsTimer.Stop();
        SaveSession();
        StopCurrent();
        Video.MediaPlayer = null;
        _player?.Dispose();
        _vlc?.Dispose();
    }

    private void SaveSession()
    {
        if (_active && _player is { } player)
        {
            var duration = player.Length;
            var position = player.Time;
            if (player.State == VLCState.Ended || duration > 0 && position >= duration)
                _session = _session with { PositionMilliseconds = 0 };
            else if (duration > 0 && position >= 0)
                _session = _session with { PositionMilliseconds = position };
        }

        if (_session == _loadedSession)
            return;
        try { _sessionStore.Save(_session); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Không lưu được phiên phát MP34: {0}", ex.Message);
        }
    }

    private void OpenFile(object sender, RoutedEventArgs e)
    {
        // Use the Shell's This PC folder to show the available drives on any Windows display language.
        const string thisPc = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
        var dialog = new OpenFileDialog
        {
            Title = "Chọn tệp MP3 hoặc MP4",
            InitialDirectory = thisPc,
            Filter = "Tệp MP3 và MP4|*.mp3;*.mp4|Tất cả tệp|*.*"
        };
        if (dialog.ShowDialog(this) == true)
            OpenSingleFile(dialog.FileName);
    }

    private bool OpenSingleFile(string path)
    {
        if (_player is null)
            return false;
        if (!MediaLibrary.Supports(path) || !File.Exists(path))
        {
            ShowError($"Không tìm thấy tệp MP3 hoặc MP4 có thể mở: {path}");
            return false;
        }

        _scan?.Cancel();
        _resumePending = false;
        SetFileList([Path.GetFullPath(path)], standalone: true);
        StartFolder(0);
        _session = _session with { Folder = null };
        return true;
    }

    private void SetFileList(string[] files, bool standalone)
    {
        _folderFiles = files;
        Files.ItemsSource = files.Select(path => new MediaItem(path)).ToArray();
        FolderFilesButton.Content = standalone ? "Tệp đang mở" : "Tệp trong thư mục";
        AutomationProperties.SetName(Files, standalone ? "Tệp đang mở" : "Tệp MP3 và MP4 trong thư mục");
        ShowLibrary(false);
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
            _session = _session with { Folder = folder };
            SetFileList(files, standalone: false);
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
        GetPlaylistPanel().ShowIndex();
        ShowLibrary(true);
    }

    private PlaylistPanel GetPlaylistPanel()
    {
        if (_playlistPanel is null)
        {
            Playlist[] playlists = [];
            string? loadError = null;
            try { playlists = _store.Load(); }
            catch (Exception ex) { loadError = $"Không tải được playlist: {ex.Message}"; }
            _playlistPanel = new PlaylistPanel(playlists, loadError, SavePlaylists, StartPlayback);
            _playlistPanel.TrackSelectionChanged += (_, _) => UpdatePlayButton();
            PlaylistHost.Content = _playlistPanel;
        }
        return _playlistPanel;
    }

    private void OpenFolderList(object sender, RoutedEventArgs e) => ShowLibrary(false);

    private bool IsPlaylistView => PlaylistHost.Visibility == Visibility.Visible;

    private void ShowLibrary(bool showPlaylists)
    {
        FolderFilesView.Visibility = showPlaylists ? Visibility.Collapsed : Visibility.Visible;
        PlaylistHost.Visibility = showPlaylists ? Visibility.Visible : Visibility.Collapsed;
        var selected = showPlaylists ? PlaylistsButton : FolderFilesButton;
        var other = showPlaylists ? FolderFilesButton : PlaylistsButton;
        selected.SetResourceReference(StyleProperty, "Primary");
        other.ClearValue(StyleProperty);
        UpdatePlayButton();
    }

    private void SavePlaylists(Playlist[] playlists, Playlist? previous, Playlist? replacement)
    {
        _store.Save(playlists);
        if (previous is not null && string.Equals(previous.Name, _session.PlaylistName, StringComparison.CurrentCultureIgnoreCase))
            _session = _session with { PlaylistName = replacement?.Name };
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
        _queue.Reset(files.Length, TrackIndex(files, _current));
    }

    private void OpenExport(object sender, RoutedEventArgs e)
    {
        try
        {
            var selected = IsPlaylistView ? _playlistPanel?.SelectedTrack : Files.SelectedItem as MediaItem;
            var dialog = new ExportWindow(MediaExporter.Discover(), selected?.Path ?? _current,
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
        if (Keyboard.Modifiers == ModifierKeys.None &&
            (e.Key == Key.F11 && FullscreenButton.IsEnabled || e.Key == Key.Escape && _fullscreen))
        {
            e.Handled = true;
            if (!e.IsRepeat)
                SetFullscreen(!_fullscreen);
        }
        else if (_fullscreen)
        {
            ShowFullscreenControls();
        }
    }

    private void FullscreenMouseActivity(object sender, MouseEventArgs e)
    {
        if (_fullscreen)
            ShowFullscreenControls();
    }

    private void ShowFullscreenControls()
    {
        PlaybackControls.Visibility = Visibility.Visible;
        _fullscreenControlsTimer.Stop();
        _fullscreenControlsTimer.Start();
    }

    private void HideFullscreenControls(object? sender, EventArgs e)
    {
        if (Mouse.Captured is DependencyObject captured && PlaybackControls.IsAncestorOf(captured))
            return;

        _fullscreenControlsTimer.Stop();
        if (PlaybackControls.IsKeyboardFocusWithin)
            FullscreenOverlay.Focus();
        PlaybackControls.Visibility = Visibility.Collapsed;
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

        Header.Visibility = FolderPanel.Visibility = StatusPanel.Visibility =
            fullscreen ? Visibility.Collapsed : Visibility.Visible;
        FolderColumn.MinWidth = fullscreen ? 0 : 306;
        FolderColumn.Width = fullscreen ? new GridLength(0) : new GridLength(0.9, GridUnitType.Star);
        VideoGap.Width = new GridLength(fullscreen ? 0 : 18);
        PlayerLayout.Margin = fullscreen ? new Thickness(0) : new Thickness(24, 18, 24, 14);
        VideoPanel.CornerRadius = new CornerRadius(fullscreen ? 0 : 18);
        SetButtonIcon(FullscreenButton, fullscreen ? "ExitFullscreenIcon" : "FullscreenIcon",
            fullscreen ? "Thoát toàn màn hình" : "Toàn màn hình", fullscreen ? "Esc hoặc F11" : "F11");
        UpdatePlayButton();
        if (fullscreen)
        {
            WindowedControls.Children.Remove(PlaybackControls);
            FullscreenOverlay.Children.Add(PlaybackControls);
            PlaybackControls.Margin = new Thickness(20, 0, 20, 16);
            FullscreenOverlay.Visibility = Visibility.Visible;
            ShowFullscreenControls();
            if (!FullscreenOverlay.Focus())
                Focus();
        }
        else
        {
            _fullscreenControlsTimer.Stop();
            FullscreenOverlay.Children.Remove(PlaybackControls);
            FullscreenOverlay.Visibility = Visibility.Collapsed;
            WindowedControls.Children.Add(PlaybackControls);
            PlaybackControls.Margin = new Thickness(0, 16, 0, 0);
            PlaybackControls.Visibility = Visibility.Visible;
            FullscreenButton.Focus();
        }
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
        => StartQueue(playlist, playlist?.Files ?? _folderFiles, row);

    private void StartQueue(Playlist? playlist, string[] files, int row)
    {
        if (_player is null || files.Length == 0)
            return;
        if (!ReferenceEquals(_playingPlaylist, playlist) ||
            !_playingFiles.SequenceEqual(files, StringComparer.OrdinalIgnoreCase))
        {
            _playingPlaylist = playlist;
            _playingFiles = files;
            _queue.Reset(_playingFiles.Length);
        }
        ClearError();
        if (row >= 0)
            _queue.Select(row);
        Advance(row >= 0 ? row : _queue.Next(), NewAttemptSet());
    }

    private bool ControlsCurrentTrack()
    {
        if (!_active || _fullscreen)
            return _active;
        if (!IsPlaylistView)
            return Files.SelectedIndex < 0 || _playingPlaylist is null && _queue.Current == Files.SelectedIndex;
        if (_playlistPanel?.OpenedPlaylist is not { } playlist)
            return true;
        return ReferenceEquals(_playingPlaylist, playlist) &&
            (_playlistPanel.SelectedTrackIndex < 0 || _queue.Current == _playlistPanel.SelectedTrackIndex);
    }

    private void TogglePlayback(object sender, RoutedEventArgs e)
    {
        if (ControlsCurrentTrack())
        {
            _paused = !_paused;
            _player!.SetPause(_paused);
            SetPlaybackStatus(_paused ? "Tạm dừng" : "Đang phát");
            UpdatePlayButton();
            return;
        }
        PlayLibrarySelection();
    }

    private void PlayLibrarySelection()
    {
        if (TryResume())
            return;
        if (!IsPlaylistView)
            StartFolder(Files.SelectedIndex);
        else if (_playlistPanel?.OpenedPlaylist is { } playlist)
            StartPlayback(playlist, _playlistPanel.SelectedTrackIndex);
    }

    private bool TryResume()
    {
        if (!_resumePending || _session.Track is not { } track)
            return false;

        var playlist = IsPlaylistView ? _playlistPanel?.OpenedPlaylist : null;
        var selected = IsPlaylistView ? _playlistPanel?.SelectedTrack : Files.SelectedItem as MediaItem;
        if ((selected is not null && !SameTrack(selected.Path, track)) ||
            (playlist is not null && TrackIndex(playlist.Files, track) < 0))
            return false;

        if (playlist is null && _session.PlaylistName is { } name)
            playlist = GetPlaylistPanel().FindPlaylist(name);
        var playlistRow = playlist is null ? -1 : TrackIndex(playlist.Files, track);
        var folderRow = TrackIndex(_folderFiles, track);
        if (playlistRow >= 0)
            StartPlayback(playlist, playlistRow);
        else if (folderRow >= 0)
            StartFolder(folderRow);
        else
            StartQueue(null, [track], 0);
        return true;
    }

    private static int TrackIndex(string[] files, string? path) => Array.FindIndex(files, file => SameTrack(file, path));

    private static bool SameTrack(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private void FolderSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded)
            UpdatePlayButton();
    }

    private void UpdatePlayButton()
    {
        var canPause = ControlsCurrentTrack() && !_paused;
        SetButtonIcon(PlayButton, canPause ? "PauseIcon" : "PlayIcon", canPause ? "Tạm dừng" : "Phát");
    }

    private void SetButtonIcon(Button button, string resource, string label, string? tooltip = null)
    {
        button.Content = FindResource(resource);
        button.ToolTip = tooltip ?? label;
        AutomationProperties.SetName(button, label);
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
            PlayLibrarySelection();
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
                Files.SelectedIndex = TrackIndex(_folderFiles, path);
                if (Files.SelectedItem is { } item)
                    Files.ScrollIntoView(item);
            }
            else
                _playlistPanel?.SelectPlayingTrack(_playingPlaylist, index);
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
        _resumePending = false;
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
        var position = _resumePending && SameTrack(path, _session.Track) ? _session.PositionMilliseconds : 0;
        if (position > 0)
            _media.AddOption(FormattableString.Invariant($":start-time={position / 1000d}"));
        _onEnd = (_, _) => Dispatcher.BeginInvoke(() => MediaFinished(attempt, path, attempted, backwards, false));
        _onError = (_, _) => Dispatcher.BeginInvoke(() => MediaFinished(attempt, path, attempted, backwards, true));
        _player!.EndReached += _onEnd;
        _player.EncounteredError += _onError;
        if (!_player.Play(_media))
            throw new IOException("LibVLC không mở được tệp.");
        _resumePending = false;
        _session = _session with { Track = path, PlaylistName = _playingPlaylist?.Name, PositionMilliseconds = position };
        UpdatePlayButton();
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
        {
            _session = _session with { PositionMilliseconds = 0 };
            Advance(_queue.Next(), NewAttemptSet());
        }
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
        UpdatePlayButton();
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
        if (VolumeButton is not null)
        {
            var muted = e.NewValue == 0;
            SetButtonIcon(VolumeButton, muted ? "MuteIcon" : "VolumeIcon", muted ? "Bật tiếng" : "Tắt tiếng");
        }
    }

    private void ToggleMute(object sender, RoutedEventArgs e)
    {
        if (Volume.Value > 0)
        {
            _volumeBeforeMute = Volume.Value;
            Volume.Value = 0;
        }
        else
            Volume.Value = _volumeBeforeMute;
    }

    private void ShowError(string message)
    {
        PlaybackError.Text = message;
        PlaybackError.Visibility = Visibility.Visible;
    }

    private void ClearError() => PlaybackError.Visibility = Visibility.Collapsed;
}
