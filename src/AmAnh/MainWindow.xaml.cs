using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using Geometry = System.Windows.Media.Geometry;

namespace AmAnh;

public partial class MainWindow : Window
{
    private enum LibraryView { Folder, Playlists, Search }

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
    private readonly DispatcherTimer _videoCursorTimer;
    private readonly CancellationTokenSource _closing = new();
    private CancellationTokenSource? _scan;
    private LibraryView _libraryView;
    private string[] _folderFiles = [];
    private MediaItem[] _searchFiles = [];
    private string[] _playingFiles = [];
    private Playlist? _playingPlaylist;
    private bool _editingSeek;
    private bool _updatingSeek;
    private bool _paused;
    private bool _active;
    private bool _fullscreen;
    private bool _videoPoppedOut;
    private VideoPopoutWindow? _popout;
    private bool _openShortcutPending;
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
        UiText.UseEnglish = _appearance.LoadEnglish();
        var dark = _appearance.LoadDark();
        ((App)Application.Current).ApplyTheme(dark);
        InitializeComponent();
        ThemePicker.SelectedIndex = dark ? 1 : 0;
        LanguagePicker.SelectedIndex = UiText.UseEnglish ? 1 : 0;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => UpdatePlayer();
        _fullscreenControlsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _fullscreenControlsTimer.Tick += HideFullscreenControls;
        _videoCursorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _videoCursorTimer.Tick += HideVideoCursor;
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
            ShowError(UiText.Format("ThemeSaveError", ex.Message));
        }
    }

    private void LanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || LanguagePicker.SelectedIndex < 0)
            return;

        var english = LanguagePicker.SelectedIndex == 1;
        try
        {
            _appearance.SaveLanguage(english);
            LanguagePicker.ToolTip = english == UiText.UseEnglish ? null : UiText.Get("LanguageChanged");
            Status.Text = (string?)LanguagePicker.ToolTip ?? UiText.Get("Ready");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError(UiText.Format("LanguageSaveError", ex.Message));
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
            ShowError(UiText.Format("VlcStartupError", ex.Message));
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
        TrackKind.Text = UiText.Get("LastPlayed");
        TrackTitle.Text = Path.GetFileNameWithoutExtension(track);
        Elapsed.Text = MediaTime.Format(TimeSpan.FromTicks(_session.PositionMilliseconds * TimeSpan.TicksPerMillisecond));
        Status.Text = UiText.Format("ResumeReady", Path.GetFileName(track));
    }

    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        _closing.Cancel();
        SeekPreview.IsOpen = false;
        _timer.Stop();
        _fullscreenControlsTimer.Stop();
        _videoCursorTimer.Stop();
        SaveSession();
        StopCurrent();
        Video.MediaPlayer = null;
        _popout?.Close();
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
            Trace.TraceWarning(UiText.Get("SessionSaveError"), ex.Message);
        }
    }

    private void OpenFile(object sender, RoutedEventArgs e)
    {
        // Use the Shell's This PC folder to show the available drives on any Windows display language.
        const string thisPc = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
        var dialog = new OpenFileDialog
        {
            Title = UiText.Get("ChooseMediaFile"),
            InitialDirectory = thisPc,
            Filter = UiText.Get("MediaFilter")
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
            ShowError(UiText.Format("OpenMediaError", path));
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
        FolderFilesButton.Content = standalone ? UiText.Get("OpenFileList") : UiText.Get("FolderFiles");
        AutomationProperties.SetName(Files, standalone ? UiText.Get("OpenFileList") : UiText.Get("FolderMedia"));
        ShowLibrary(LibraryView.Folder);
    }

    private async void OpenFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = UiText.Get("ChooseMediaFolder") };
        if (dialog.ShowDialog(this) == true)
            await LoadFolderAsync(dialog.FolderName);
    }

    private async Task OpenFileOrFolderAsync()
    {
        var owner = _fullscreen || _videoPoppedOut ? Window.GetWindow(FullscreenOverlay) ?? this : this;
        if (FileOrFolderPicker.Show(new WindowInteropHelper(owner).Handle) is not { } path)
            return;

        if (Directory.Exists(path))
            await LoadFolderAsync(path);
        else
            OpenSingleFile(path);
    }

    internal async Task LoadFolderAsync(string folder)
    {
        _scan?.Cancel();
        using var scan = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _scan = scan;
        Status.Text = UiText.Get("ScanningFolder");
        try
        {
            var files = await MediaLibrary.ScanAsync(folder, scan.Token);
            scan.Token.ThrowIfCancellationRequested();
            _session = _session with { Folder = folder };
            SetFileList(files, standalone: false);
            if (_playingPlaylist is null && (_active || _playingFiles.Length > 0))
                UpdatePlaybackFiles(files);
            Status.Text = _folderFiles.Length == 0 ? UiText.Get("EmptyFolder") :
                UiText.Format("FolderCount", _folderFiles.Length, folder);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Status.Text = UiText.Get("FolderScanFailed");
            ShowError(UiText.Format("FolderOpenError", ex.Message));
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
        ShowLibrary(LibraryView.Playlists);
    }

    private PlaylistPanel GetPlaylistPanel()
    {
        if (_playlistPanel is null)
        {
            Playlist[] playlists = [];
            string? loadError = null;
            try { playlists = _store.Load(); }
            catch (Exception ex) { loadError = UiText.Format("PlaylistLoadError", ex.Message); }
            _playlistPanel = new PlaylistPanel(playlists, loadError, SavePlaylists, StartPlayback);
            _playlistPanel.TrackSelectionChanged += (_, _) => UpdatePlayButton();
            PlaylistHost.Content = _playlistPanel;
        }
        return _playlistPanel;
    }

    private void OpenFolderList(object sender, RoutedEventArgs e) => ShowLibrary(LibraryView.Folder);

    private void OpenSearch(object sender, RoutedEventArgs e) => ShowSearch();

    private void ShowSearch()
    {
        _searchFiles = _folderFiles.Concat(GetPlaylistPanel().SavedPlaylists.SelectMany(playlist => playlist.Files))
            .Where(MediaLibrary.Supports)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => new MediaItem(path))
            .ToArray();
        RefreshSearchResults();
        ShowLibrary(LibraryView.Search);
        SearchText.Focus();
    }

    private void SearchTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_libraryView == LibraryView.Search)
            RefreshSearchResults();
    }

    private void SearchTypeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_libraryView == LibraryView.Search)
            RefreshSearchResults();
    }

    private void RefreshSearchResults()
    {
        var query = SearchText.Text.Trim().Replace('đ', 'd').Replace('Đ', 'D');
        var format = (SearchType.SelectedItem as ComboBoxItem)?.Tag as string;
        var selection = SearchResults.SelectedItem as MediaItem;
        var results = _searchFiles.Where(item =>
            (format is null || item.Format == format) &&
            (query.Length == 0 || CultureInfo.InvariantCulture.CompareInfo.IndexOf(
                Path.GetFileName(item.Path).Replace('đ', 'd').Replace('Đ', 'D'), query,
                CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)).ToArray();

        SearchResults.ItemsSource = results;
        if (selection is not null)
            SearchResults.SelectedItem = results.FirstOrDefault(item => SameTrack(item.Path, selection.Path));
        EmptySearch.Text = _searchFiles.Length == 0
            ? UiText.Get("SearchEmptyLibrary")
            : UiText.Get("SearchNoResults");
        EmptySearch.Visibility = results.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private MediaItem? SelectedLibraryTrack => _libraryView switch
    {
        LibraryView.Playlists => _playlistPanel?.SelectedTrack,
        LibraryView.Search => SearchResults.SelectedItem as MediaItem,
        _ => Files.SelectedItem as MediaItem
    };

    private void ShowLibrary(LibraryView view)
    {
        _libraryView = view;
        SetTab(FolderFilesButton, FolderFilesView, LibraryView.Folder);
        SetTab(PlaylistsButton, PlaylistHost, LibraryView.Playlists);
        SetTab(SearchButton, SearchView, LibraryView.Search);
        UpdatePlayButton();

        void SetTab(Button button, FrameworkElement panel, LibraryView tab)
        {
            panel.Visibility = view == tab ? Visibility.Visible : Visibility.Collapsed;
            if (view == tab)
                button.SetResourceReference(StyleProperty, "Primary");
            else
                button.ClearValue(StyleProperty);
        }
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
            SetPlaybackStatus(_paused ? UiText.Get("PlaybackPaused") : UiText.Get("Playing"));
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
            var dialog = new ExportWindow(MediaExporter.Discover(), SelectedLibraryTrack?.Path ?? _current,
                source => _active && string.Equals(source, _current, StringComparison.OrdinalIgnoreCase) && _player!.Time >= 0
                    ? TimeSpan.FromMilliseconds(_player.Time) : null) { Owner = this };
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, UiText.Get("Export"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void MediaDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox list && e.OriginalSource is DependencyObject origin &&
            ItemsControl.ContainerFromElement(list, origin) is ListBoxItem item &&
            list.ItemContainerGenerator.ItemFromContainer(item) is MediaItem media)
            PlayMediaItem(list, media);
    }

    private void MediaKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is ListBox { SelectedItem: MediaItem media } list)
        {
            e.Handled = true;
            PlayMediaItem(list, media);
        }
    }

    private void PlayMediaItem(ListBox list, MediaItem media)
    {
        if (list == SearchResults)
            PlaySearchResult(media);
        else
            StartFolder(TrackIndex(_folderFiles, media.Path));
    }

    protected override void OnDeactivated(EventArgs e)
    {
        _openShortcutPending = false;
        SeekPreview.IsOpen = false;
        RestoreVideoCursor();
        base.OnDeactivated(e);
    }

    private async void WindowKeyDown(object sender, KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        if (e.Key == Key.K && modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                _openShortcutPending = true;
            return;
        }

        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
            return;

        var open = _openShortcutPending && e.Key == Key.O &&
            modifiers is ModifierKeys.None or ModifierKeys.Control;
        _openShortcutPending = false;
        if (open)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                await OpenFileOrFolderAsync();
            return;
        }

        if (!_fullscreen && e.Key == Key.F && modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                ShowSearch();
        }
        else if (modifiers == ModifierKeys.None &&
            (e.Key == Key.F11 && FullscreenButton.IsEnabled || e.Key == Key.Escape && _fullscreen))
        {
            e.Handled = true;
            if (!e.IsRepeat)
                SetFullscreen(!_fullscreen);
        }
        else if (modifiers == ModifierKeys.None && e.Key == Key.Escape && _videoPoppedOut)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                ReturnVideoToMain(activateMain: true);
        }
        else
        {
            if (_fullscreen)
                ShowFullscreenControls();

            if (modifiers == ModifierKeys.None && e.OriginalSource is not TextBox &&
                !LanguagePicker.IsDropDownOpen && !ThemePicker.IsDropDownOpen && !SearchType.IsDropDownOpen)
                HandlePlaybackShortcut(e);
        }
    }

    private void HandlePlaybackShortcut(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space when _active && e.OriginalSource is not (ButtonBase or ComboBox):
                if (!e.IsRepeat)
                    ToggleCurrentPlayback();
                break;
            case Key.Left when _active:
                SeekBy(-5000);
                break;
            case Key.Right when _active:
                SeekBy(5000);
                break;
            case Key.Up:
                Volume.Value = Math.Min(Volume.Maximum, Volume.Value + 5);
                break;
            case Key.Down:
                Volume.Value = Math.Max(Volume.Minimum, Volume.Value - 5);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void VideoMouseActivity(object sender, MouseEventArgs e)
    {
        RestoreVideoCursor();
        _videoCursorTimer.Start();
        if (_fullscreen)
            ShowFullscreenControls();
    }

    private void VideoMouseLeave(object sender, MouseEventArgs e) => RestoreVideoCursor();

    private void RestoreVideoCursor()
    {
        _videoCursorTimer.Stop();
        if (FullscreenOverlay.Cursor != Cursors.None)
            return;

        FullscreenOverlay.ClearValue(CursorProperty);
        Mouse.UpdateCursor();
    }

    private void HideVideoCursor(object? sender, EventArgs e)
    {
        if (Mouse.Captured is DependencyObject captured && FullscreenOverlay.IsAncestorOf(captured))
            return;

        _videoCursorTimer.Stop();
        FullscreenOverlay.Cursor = Cursors.None;
        Mouse.UpdateCursor();
    }

    private void VideoClick(object sender, MouseButtonEventArgs e)
    {
        if (!_active || Video.Visibility != Visibility.Visible || e.OriginalSource != FullscreenOverlay)
            return;

        e.Handled = true;
        FullscreenOverlay.Focus();
        ToggleCurrentPlayback();
    }

    private void ShowFullscreenControls()
    {
        PlaybackControls.Visibility = Visibility.Visible;
        _fullscreenControlsTimer.Stop();
        _fullscreenControlsTimer.Start();
    }

    private void HideFullscreenControls(object? sender, EventArgs e)
    {
        if (SeekPreview.IsOpen || Mouse.Captured is DependencyObject captured && PlaybackControls.IsAncestorOf(captured))
            return;

        _fullscreenControlsTimer.Stop();
        if (PlaybackControls.IsKeyboardFocusWithin)
            FullscreenOverlay.Focus();
        PlaybackControls.Visibility = Visibility.Collapsed;
    }

    private void ToggleFullscreen(object sender, RoutedEventArgs e) => SetFullscreen(!_fullscreen);

    private void ToggleVideoPopout(object sender, RoutedEventArgs e)
    {
        if (_videoPoppedOut)
        {
            ReturnVideoToMain(activateMain: true);
            return;
        }
        if (Video.Visibility != Visibility.Visible)
            return;

        SetFullscreen(false);
        if (_popout is null)
        {
            _popout = new VideoPopoutWindow();
            _popout.PreviewKeyDown += WindowKeyDown;
            _popout.Closing += PopoutClosing;
        }

        _videoPoppedOut = true;
        PopoutPlaceholder.Visibility = Visibility.Visible;
        SeekPreview.IsOpen = false;
        RestoreVideoCursor();
        SetCompactControls(true);
        MovePlaybackControls(FullscreenOverlay, new Thickness(8, 0, 8, 8));
        SetButtonIcon(PopoutButton, "ReturnVideoIcon", UiText.Get("ReturnToMain"));

        // Move the existing VideoView so the active LibVLC output keeps the same HWND.
        MainVideoHost.Children.Remove(Video);
        _popout.VideoHost.Children.Add(Video);
        _popout.Show();
        _popout.Activate();
        UpdatePlayButton();
    }

    private void PopoutClosing(object? sender, CancelEventArgs e)
    {
        if (_closing.IsCancellationRequested)
            return;

        e.Cancel = true;
        ReturnVideoToMain(activateMain: true);
    }

    private void ReturnVideoToMain(bool activateMain = false)
    {
        if (!_videoPoppedOut || _popout is null)
            return;

        _videoPoppedOut = false;
        SeekPreview.IsOpen = false;
        RestoreVideoCursor();
        _popout.VideoHost.Children.Remove(Video);
        MainVideoHost.Children.Insert(0, Video);
        _popout.Hide();
        PopoutPlaceholder.Visibility = Visibility.Collapsed;
        MovePlaybackControls(WindowedControls, new Thickness(0, 16, 0, 0));
        SetCompactControls(false);
        SetButtonIcon(PopoutButton, "PopoutIcon", UiText.Get("OpenPopout"));
        if (activateMain)
        {
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
            PopoutButton.Focus();
        }
        UpdatePlayButton();
    }

    private void MovePlaybackControls(Grid host, Thickness margin)
    {
        ((Grid)PlaybackControls.Parent).Children.Remove(PlaybackControls);
        host.Children.Add(PlaybackControls);
        PlaybackControls.Margin = margin;
        PlaybackControls.Visibility = Visibility.Visible;
    }

    private void SetCompactControls(bool compact)
    {
        PreviousButton.Visibility = NextButton.Visibility = Shuffle.Visibility = RepeatButton.Visibility =
            VolumeText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        PlaybackControls.Padding = compact ? new Thickness(8, 4, 8, 4) : new Thickness(16, 8, 16, 8);
    }

    private void SetFullscreen(bool fullscreen)
    {
        if (_fullscreen == fullscreen)
            return;

        if (fullscreen)
            ReturnVideoToMain(activateMain: true);

        SeekPreview.IsOpen = false;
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
            fullscreen ? UiText.Get("ExitFullscreen") : UiText.Get("Fullscreen"), fullscreen ? UiText.Get("ExitFullscreenShortcut") : "F11");
        UpdatePlayButton();
        if (fullscreen)
        {
            MovePlaybackControls(FullscreenOverlay, new Thickness(20, 0, 20, 16));
            ShowFullscreenControls();
            if (!FullscreenOverlay.Focus())
                Focus();
        }
        else
        {
            _fullscreenControlsTimer.Stop();
            MovePlaybackControls(WindowedControls, new Thickness(0, 16, 0, 0));
            FullscreenButton.Focus();
        }
    }

    private void SetVideoVisible(bool visible)
    {
        if (!visible)
        {
            RestoreVideoCursor();
            ReturnVideoToMain();
            SetFullscreen(false);
        }
        if (visible != (Video.Visibility == Visibility.Visible))
        {
            var oldHost = visible ? TrackCard : FullscreenOverlay;
            var newHost = visible ? FullscreenOverlay : TrackCard;
            oldHost.Children.Remove(PlaybackFeedback);
            newHost.Children.Add(PlaybackFeedback);
        }
        Video.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        TrackCard.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        FullscreenButton.IsEnabled = PopoutButton.IsEnabled = visible;
    }

    private void StartFolder(int row) => StartPlayback(null, row);

    private void PlaySearchResult(MediaItem media)
    {
        var row = TrackIndex(_folderFiles, media.Path);
        if (row >= 0)
        {
            StartFolder(row);
            return;
        }

        foreach (var playlist in GetPlaylistPanel().SavedPlaylists)
        {
            row = TrackIndex(playlist.Files, media.Path);
            if (row >= 0)
            {
                StartPlayback(playlist, row);
                return;
            }
        }
    }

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
        if (!_active || _fullscreen || _videoPoppedOut)
            return _active;
        if (_libraryView == LibraryView.Search)
            return SelectedLibraryTrack is not { } result || SameTrack(result.Path, _current);
        if (_libraryView == LibraryView.Folder)
            return Files.SelectedIndex < 0 || _playingPlaylist is null && _queue.Current == Files.SelectedIndex;
        if (_playlistPanel?.OpenedPlaylist is not { } playlist)
            return true;
        return ReferenceEquals(_playingPlaylist, playlist) &&
            (_playlistPanel.SelectedTrackIndex < 0 || _queue.Current == _playlistPanel.SelectedTrackIndex);
    }

    private void TogglePlayback(object sender, RoutedEventArgs e)
    {
        if (ControlsCurrentTrack())
            ToggleCurrentPlayback();
        else
            PlayLibrarySelection();
    }

    private void ToggleCurrentPlayback()
    {
        _paused = !_paused;
        _player!.SetPause(_paused);
        SetPlaybackStatus(_paused ? UiText.Get("PlaybackPaused") : UiText.Get("Playing"));
        UpdatePlayButton();
    }

    private void PlayLibrarySelection()
    {
        if (_libraryView == LibraryView.Search)
        {
            if (SelectedLibraryTrack is { } result)
                PlaySearchResult(result);
            return;
        }
        if (TryResume())
            return;
        if (_libraryView == LibraryView.Folder)
            StartFolder(Files.SelectedIndex);
        else if (_playlistPanel?.OpenedPlaylist is { } playlist)
            StartPlayback(playlist, _playlistPanel.SelectedTrackIndex);
    }

    private bool TryResume()
    {
        if (!_resumePending || _session.Track is not { } track)
            return false;

        var playlist = _libraryView == LibraryView.Playlists ? _playlistPanel?.OpenedPlaylist : null;
        var selected = SelectedLibraryTrack;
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

    private void MediaSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded)
            UpdatePlayButton();
    }

    private void UpdatePlayButton()
    {
        var canPause = ControlsCurrentTrack() && !_paused;
        SetButtonIcon(PlayButton, canPause ? "PauseIcon" : "PlayIcon", canPause ? UiText.Get("Paused") : UiText.Get("Play"));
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

    private void ChangeRepeat(object sender, RoutedEventArgs e)
    {
        _queue.Repeat = _queue.Repeat switch
        {
            RepeatMode.Off => RepeatMode.All,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off
        };
        var (icon, label) = _queue.Repeat switch
        {
            RepeatMode.All => ("RepeatIcon", UiText.Get("RepeatAll")),
            RepeatMode.One => ("RepeatOneIcon", UiText.Get("RepeatOne")),
            _ => ("RepeatIcon", UiText.Get("RepeatOff"))
        };
        if (_queue.Repeat == RepeatMode.Off)
        {
            RepeatButton.ClearValue(BackgroundProperty);
            RepeatButton.ClearValue(ForegroundProperty);
        }
        else
        {
            RepeatButton.SetResourceReference(BackgroundProperty, "Selected");
            RepeatButton.SetResourceReference(ForegroundProperty, "Accent");
        }
        SetButtonIcon(RepeatButton, icon, label);
    }

    private static HashSet<string> NewAttemptSet() => new(StringComparer.OrdinalIgnoreCase);

    private void Advance(int index, HashSet<string> attempted, bool backwards = false)
    {
        StopCurrent();
        // A retry can cross a repeat or shuffle boundary. Allow a full pass to reach untried files.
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
            if (_libraryView == LibraryView.Search)
            {
                SearchResults.SelectedItem = SearchResults.Items.Cast<MediaItem>().FirstOrDefault(item => SameTrack(item.Path, path));
                if (SearchResults.SelectedItem is { } result)
                    SearchResults.ScrollIntoView(result);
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
                    ShowError(UiText.Format("PlaybackError", Path.GetFileName(path), ex.Message));
                }
            }
            else
                ShowError(UiText.Format("PlaybackMissing", Path.GetFileName(path)));
            index = backwards ? _queue.Previous() : _queue.Next();
        }
        _resumePending = false;
        _current = null;
        SetVideoVisible(false);
        TrackKind.Text = "";
        TrackTitle.Text = UiText.Get("NoTrack");
        ResetTime();
        Status.Text = attempted.Count > 0 ? UiText.Get("NoPlayableFiles") : UiText.Get("EndOfList");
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
        TrackKind.Text = video ? UiText.Get("Mp4Video") : UiText.Get("Mp3Music");
        SetVideoVisible(video);
        SetPlaybackStatus(UiText.Get("Playing"));
        _media = new Media(_vlc!, path, FromType.FromPath);
        var position = _resumePending && SameTrack(path, _session.Track) ? _session.PositionMilliseconds : 0;
        if (position > 0)
            _media.AddOption(FormattableString.Invariant($":start-time={position / 1000d}"));
        _onEnd = (_, _) => Dispatcher.BeginInvoke(() => MediaFinished(attempt, path, attempted, backwards, false));
        _onError = (_, _) => Dispatcher.BeginInvoke(() => MediaFinished(attempt, path, attempted, backwards, true));
        _player!.EndReached += _onEnd;
        _player.EncounteredError += _onError;
        if (!_player.Play(_media))
            throw new IOException(UiText.Get("VlcOpenError"));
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
            ShowError(UiText.Format("PlaybackUnreadable", Path.GetFileName(path)));
            Advance(backwards ? _queue.Previous() : _queue.Next(), attempted, backwards);
        }
        else
        {
            _session = _session with { PositionMilliseconds = 0 };
            Advance(_queue.NextAfterTrack(), NewAttemptSet());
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
        Seek.Maximum = duration > 0 ? duration / 1000d : 1;
        Seek.Value = time / 1000d;
        _updatingSeek = false;
        Elapsed.Text = MediaTime.Format(TimeSpan.FromMilliseconds(time));
    }

    private void ResetTime()
    {
        _editingSeek = false;
        SeekPreview.IsOpen = false;
        Seek.IsEnabled = false;
        _updatingSeek = true;
        Seek.Value = 0;
        Seek.Maximum = 1;
        _updatingSeek = false;
        Elapsed.Text = Total.Text = "00:00:00";
    }

    private void SeekDragStarted(object sender, DragStartedEventArgs e) => _editingSeek = true;

    private void SeekHover(object sender, MouseEventArgs e)
    {
        if (!Seek.IsEnabled || Seek.Template.FindName("PART_Track", Seek) is not Track track)
            return;

        var seconds = track.ValueFromPoint(e.GetPosition(track));
        if (!double.IsFinite(seconds))
            return;

        SeekPreviewTime.Text = MediaTime.Format(TimeSpan.FromSeconds(seconds));
        var maxOffset = Math.Max(0, Seek.ActualWidth - SeekPreviewBadge.Width);
        SeekPreview.HorizontalOffset = Math.Clamp(e.GetPosition(Seek).X - SeekPreviewBadge.Width / 2, 0, maxOffset);
        SeekPreview.IsOpen = true;
    }

    private void SeekHoverEnded(object sender, MouseEventArgs e) => SeekPreview.IsOpen = false;

    private void SeekBy(long milliseconds)
    {
        if (!_editingSeek && _player is { } player)
            SeekTo(Math.Max(0, player.Time) + milliseconds);
    }

    private void SeekDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (!_editingSeek)
            return;
        _editingSeek = false;
        if (!e.Canceled)
            SeekTo((long)(Seek.Value * 1000));
    }

    private void SeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSeek || !_active)
            return;
        Elapsed.Text = MediaTime.Format(TimeSpan.FromSeconds(e.NewValue));
        if (!_editingSeek)
            SeekTo((long)(e.NewValue * 1000));
    }

    private void SeekTo(long milliseconds)
    {
        if (!_active || _player is not { IsSeekable: true } player)
            return;

        var duration = player.Length;
        if (duration <= 0)
            return;
        var position = Math.Clamp(milliseconds, 0, duration);
        var icon = position < player.Time ? "SeekBackIcon" : "SeekForwardIcon";
        player.Time = position;
        ShowPlaybackFeedback(icon, MediaTime.Format(TimeSpan.FromMilliseconds(position)));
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
            SetButtonIcon(VolumeButton, muted ? "MuteIcon" : "VolumeIcon", muted ? UiText.Get("Unmute") : UiText.Get("Mute"));
            if (IsLoaded)
                ShowPlaybackFeedback(muted ? "MuteIcon" : "VolumeIcon", UiText.Format("VolumeFeedback", (int)e.NewValue));
        }
    }

    private void ShowPlaybackFeedback(string icon, string message)
    {
        FeedbackIcon.Data = (Geometry)FindResource(icon);
        FeedbackText.Text = message;
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(PlaybackFeedback.Opacity, TimeSpan.Zero));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(100)));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(700)));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.FromMilliseconds(1000)));
        PlaybackFeedback.BeginAnimation(OpacityProperty, animation);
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
