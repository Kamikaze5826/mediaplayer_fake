using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AmAnh;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var root = Path.Combine(Path.GetTempPath(), $"mp34 thử nghiệm {Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            CheckQueueAndTimes();
            var data = Path.Combine(root, "Dữ liệu");
            CheckStorage(data);
            Console.WriteLine("PASS: hàng đợi, định dạng mốc và lưu JSON.");
            if (args.Contains("--core-only"))
                return 0;
            var bin = Path.GetFullPath(args.FirstOrDefault(arg => !arg.StartsWith("--")) ??
                Path.Combine("tools", "ffmpeg"));
            var ffmpeg = Path.Combine(bin, "ffmpeg.exe");
            var exporter = new MediaExporter(ffmpeg, Path.Combine(bin, "ffprobe.exe"));
            var fixtures = MakeFixtures(root, ffmpeg).GetAwaiter().GetResult();
            CheckExports(root, fixtures, exporter).GetAwaiter().GetResult();
            if (args.Contains("--wpf"))
                CheckWpf(root, data, fixtures);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void CheckQueueAndTimes()
    {
        var queue = new PlaybackQueue(new Random(11));
        queue.Reset(3);
        Check(queue.Next() == 0 && queue.Next() == 1 && queue.Next() == 2 && queue.Next() == -1, "Thứ tự phát");
        Check(queue.Previous() == 1, "Bài trước");
        queue.Reset(5, 2);
        queue.SetShuffle(true);
        var cycle = new[] { queue.Current, queue.Next(), queue.Next(), queue.Next(), queue.Next() };
        Check(cycle.Distinct().Count() == 5, "Một lượt shuffle không lặp");
        var next = queue.Next();
        Check(next != cycle[^1], "Không lặp ở ranh giới hai lượt");
        Check(queue.Previous() == cycle[^1] && queue.Next() == next, "Lịch sử shuffle");
        queue.Reset(1, 0);
        Check(queue.Next() == 0 && queue.Next() == 0 && queue.Previous() == -1, "Shuffle một tệp");
        queue.Repeat = RepeatMode.One;
        queue.Reset(3, 1);
        Check(queue.NextAfterTrack() == 1 && queue.Next() != 1, "Lặp một bài khi phát ngẫu nhiên và vẫn chuyển bài thủ công");
        queue.SetShuffle(false);
        queue.Repeat = RepeatMode.All;
        queue.Reset(3, 2);
        Check(queue.NextAfterTrack() == 0 && queue.NextAfterTrack() == 1, "Lặp danh sách theo thứ tự");
        queue.Reset(1, 0);
        Check(queue.NextAfterTrack() == 0, "Lặp danh sách chỉ có một tệp");
        queue.Reset(0);
        Check(queue.NextAfterTrack() == -1, "Danh sách rỗng ở chế độ lặp");

        Check(MediaTime.TryParse("1:02:03,125", out var time) &&
              MediaTime.Format(time, true) == "01:02:03.125", "Mốc có phần lẻ");
        Check(MediaTime.TryParse("70", out var seconds) && seconds.TotalSeconds == 70, "Mốc tính bằng giây");
        Check(!MediaTime.TryParse("00:60", out _) && !MediaTime.TryParse("-3", out _), "Mốc không hợp lệ");
    }

    private static void CheckStorage(string data)
    {
        var before = new Playlist("Nhạc & phim", [@"C:\Thử tệp\B.mp4", @"C:\Thử tệp\A.mp3"]);
        var store = new PlaylistStore(data);
        Check(store.Load().Length == 0, "Lần mở đầu tiên");
        store.Save([before]);
        var after = new PlaylistStore(data).Load().Single();
        Check(after.Name == before.Name && after.Files.SequenceEqual(before.Files), "JSON giữ Unicode và thứ tự");
        store.Save([new("Đã đổi tên", [before.Files[1]])]);
        Check(new PlaylistStore(data).Load().Single().Name == "Đã đổi tên", "Cập nhật playlist");
        store.Save([]);
        Check(new PlaylistStore(data).Load().Length == 0, "Xóa playlist");
        var appearance = new AppearanceStore(data);
        Check(!appearance.LoadDark(), "Giao diện sáng mặc định");
        appearance.Save(true);
        Check(new AppearanceStore(data).LoadDark(), "Lưu giao diện tối");
        appearance.Save(false);
        Check(!new AppearanceStore(data).LoadDark(), "Lưu giao diện sáng");
        Check(!appearance.LoadEnglish(), "Tiếng Việt là ngôn ngữ mặc định");
        appearance.SaveLanguage(true);
        Check(new AppearanceStore(data).LoadEnglish(), "Lưu lựa chọn tiếng Anh");
        appearance.SaveLanguage(false);
        Check(!new AppearanceStore(data).LoadEnglish(), "Lưu lựa chọn tiếng Việt");

        var sessions = new PlaybackSessionStore(data);
        var emptySession = new PlaybackSession(null, null, null, 0);
        Check(sessions.Load() == emptySession, "Chạy được khi chưa có dữ liệu phiên phát");
        var session = new PlaybackSession(@"C:\Thử tệp", before.Files[0], before.Name, 1234);
        sessions.Save(session);
        Check(new PlaybackSessionStore(data).Load() == session, "Lưu thư mục, tệp, playlist và vị trí phát");
        File.WriteAllText(Path.Combine(data, "session.json"), "{");
        Check(sessions.Load() == emptySession, "Bỏ qua dữ liệu phiên phát hỏng");
    }

    private sealed record Fixtures(string Folder, string Audio, string SecondAudio, string Video, string Silent);

    private static async Task<Fixtures> MakeFixtures(string root, string ffmpeg)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "Thư mục phát")).FullName;
        var audio = Path.Combine(folder, "01 Nhạc thử.MP3");
        var video = Path.Combine(folder, "02 Phim thử.mp4");
        var secondAudio = Path.Combine(folder, "03 Bài cuối.mp3");
        var silent = Path.Combine(root, "Video không tiếng.mp4");
        await Encode(ffmpeg, "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=44100",
            "-t", "2.5", "-c:a", "libmp3lame", audio);
        File.Copy(audio, secondAudio);
        await Encode(ffmpeg, "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25",
            "-f", "lavfi", "-i", "sine=frequency=660:sample_rate=44100",
            "-t", "2.5", "-g", "50", "-c:v", "libx264", "-c:a", "aac", video);
        await Encode(ffmpeg, "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25",
            "-t", "2.5", "-c:v", "libx264", silent);
        File.WriteAllText(Path.Combine(folder, "ghi chú.txt"), "Bỏ qua");
        return new(folder, audio, secondAudio, video, silent);
    }

    private static async Task CheckExports(string root, Fixtures files, MediaExporter exporter)
    {
        Check((await MediaLibrary.ScanAsync(files.Folder)).SequenceEqual([files.Audio, files.Video, files.SecondAudio]),
            "Quét chung MP3/MP4 và bỏ qua tệp khác");
        var audioHash = Hash(files.Audio);
        var videoHash = Hash(files.Video);
        var start = TimeSpan.FromSeconds(.55);
        var end = TimeSpan.FromSeconds(1.8);
        var mp4 = Path.Combine(root, "Phim đã cắt.mp4");
        var mp3 = Path.Combine(root, "Nhạc đã cắt.mp3");
        var extracted = Path.Combine(root, "Âm thanh từ phim.mp3");
        await CheckClip(files.Video, mp4, ExportFormat.Video);
        await CheckClip(files.Audio, mp3, ExportFormat.Audio);
        await CheckClip(files.Video, extracted, ExportFormat.Audio);
        Check(audioHash == Hash(files.Audio) && videoHash == Hash(files.Video), "Giữ nguyên nguồn");
        Console.WriteLine("PASS: quét thư mục Unicode, cắt MP4, cắt MP3 và tách MP3.");

        await ExpectError<InvalidDataException>(() => exporter.ExportAsync(files.Silent, extracted, ExportFormat.Audio,
            start, end, true, null), "không có luồng âm thanh");
        await ExpectError<ArgumentException>(() => exporter.ExportAsync(files.Audio, extracted, ExportFormat.Audio,
            end, start, true, null), "Mốc bắt đầu");
        await ExpectError<IOException>(() => exporter.ExportAsync(files.Audio, mp3, ExportFormat.Audio,
            start, end, false, null), "xác nhận");
        await ExpectError<InvalidOperationException>(() => exporter.ExportAsync(files.Audio, files.Audio, ExportFormat.Audio,
            start, end, true, null), "khác");

        var previousHash = Hash(mp3);
        using (File.Open(mp3, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await ExpectError<UnauthorizedAccessException>(() => exporter.ExportAsync(files.Video, mp3, ExportFormat.Audio,
                start, end, true, null));
            Check(previousHash == Hash(mp3), "Xuất lỗi giữ nguyên đích");
        }
        using var cancellation = new CancellationTokenSource();
        var cancelOnProgress = new CallbackProgress(_ => cancellation.Cancel());
        await ExpectError<OperationCanceledException>(() => exporter.ExportAsync(files.Video, mp3, ExportFormat.Audio,
            start, end, true, cancelOnProgress, cancellation.Token));
        Check(cancelOnProgress.Reported, "Hủy trong lần chạy FFmpeg có tiến độ");
        Check(previousHash == Hash(mp3) && !Directory.EnumerateFiles(root, ".amanh-*").Any(), "Hủy/lỗi giữ đích và dọn tệp tạm");
        await exporter.ExportAsync(files.Video, mp3, ExportFormat.Audio, start, end, true, null);
        Check(previousHash != Hash(mp3), "Ghi đè đã xác nhận");
        Console.WriteLine("PASS: kiểm tra khoảng cắt, thiếu âm thanh, xác nhận ghi đè, lỗi và hủy giữa chừng.");

        async Task CheckClip(string source, string target, ExportFormat format)
        {
            var progress = new CallbackProgress(_ => { });
            await exporter.ExportAsync(source, target, format, start, end, false, progress);
            var result = await exporter.ProbeAsync(target);
            Check(result.HasAudio && result.HasVideo == (format == ExportFormat.Video), $"Luồng xuất của {target}");
            Check(Math.Abs((result.Duration - (end - start)).TotalSeconds) < .085, $"Thời lượng xuất của {target}");
            Check(progress.Reported, "FFmpeg trả tiến độ");
        }
    }

    private static void CheckWpf(string root, string data, Fixtures fixtures)
    {
        var bad = Path.Combine(root, "Tệp hỏng.mp4");
        File.WriteAllText(bad, "invalid");
        var missing = Path.Combine(root, "Tệp đã chuyển đi.mp3");
        var playlist = new Playlist("Phát lại sau khi mở", [bad, missing, fixtures.Audio, fixtures.SecondAudio, fixtures.Video]);
        new PlaylistStore(data).Save([playlist]);
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var firstWindow = new MainWindow(data);
        app.MainWindow = firstWindow;
        Exception? failure = null;
        app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, async () =>
        {
            try { await RunWpf(); }
            catch (Exception ex) { failure = ex; }
            finally { app.Shutdown(); }
        });
        app.Run();
        if (failure is not null)
            throw new InvalidOperationException("Kiểm thử cửa sổ WPF thất bại.", failure);

        async Task RunWpf()
        {
            var window = firstWindow;
            try
            {
                await window.LoadFolderAsync(fixtures.Folder);
                var list = (ListBox)window.FindName("Files");
                var title = (TextBlock)window.FindName("TrackTitle");
                var video = (LibVLCSharp.WPF.VideoView)window.FindName("Video");
                var status = (TextBlock)window.FindName("Status");
                var fullscreen = (Button)window.FindName("FullscreenButton");
                var play = (Button)window.FindName("PlayButton");
                Check(list.Items.Count == 3, "WPF nạp thư mục hỗn hợp");
                var player = video.MediaPlayer!;
                var search = (TextBox)window.FindName("SearchText");
                var searchType = (ComboBox)window.FindName("SearchType");
                var results = (ListBox)window.FindName("SearchResults");
                var emptySearch = (TextBlock)window.FindName("EmptySearch");
                Invoke(window, "SearchButton");
                await WaitFor(() => results.IsVisible, "Mở chế độ tìm kiếm");
                Check(results.Items.Cast<MediaItem>().Select(item => item.Path)
                    .SequenceEqual([fixtures.Audio, fixtures.Video, fixtures.SecondAudio, bad, missing]),
                    "Tìm trong thư mục và playlist, mỗi đường dẫn chỉ hiện một lần");
                search.Text = "  THU  ";
                searchType.SelectedIndex = 2;
                Check(results.Items.Cast<MediaItem>().Single().Path == fixtures.Video, "Tìm không dấu và lọc video MP4");
                search.Text = "không có kết quả";
                Check(results.Items.Count == 0 && emptySearch.IsVisible, "Hiện thông báo khi không tìm được tệp");
                searchType.SelectedIndex = 1;
                search.Text = "bai cuoi";
                Check(results.Items.Cast<MediaItem>().Single().Path == fixtures.SecondAudio, "Lọc bài hát MP3 theo tên");
                var theme = (ComboBox)window.FindName("ThemePicker");
                var lightBackground = window.Background;
                var themePeer = new ComboBoxAutomationPeer(theme);
                var dropDown = (IExpandCollapseProvider)themePeer.GetPattern(PatternInterface.ExpandCollapse)!;
                dropDown.Expand();
                await WaitFor(() => theme.IsDropDownOpen, "Mở bộ chọn giao diện");
                dropDown.Collapse();
                theme.SelectedIndex = 1;
                await WaitFor(() => window.Background != lightBackground && new AppearanceStore(data).LoadDark(),
                    "Đổi giao diện tối ngay và lưu lựa chọn");
                var dialog = new ExportWindow(MediaExporter.Discover(), fixtures.Video, _ => null) { Owner = window };
                dialog.Show();
                try
                {
                    await WaitFor(() => ((ComboBox)dialog.FindName("Format")).IsEnabled, "Đọc thông tin nguồn trong hộp thoại");
                    Check(dialog.Background == window.Background, "Hộp thoại xuất dùng giao diện tối");
                }
                finally { dialog.Close(); }
                search.Text = "nhac thu";
                results.SelectedIndex = 0;
                results.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, Key.Enter)
                    { RoutedEvent = Keyboard.KeyDownEvent });
                await WaitFor(() => player.IsPlaying && player.Length > 0, "Enter trên kết quả tìm kiếm phát MP3");
                Invoke(window, "FolderFilesButton");
                await WaitFor(() => list.IsVisible && list.SelectedIndex == 0, "Danh sách thư mục chọn đúng bài phát từ tìm kiếm");
                Check(ReferenceEquals(play.Content, window.FindResource("PauseIcon")), "Hiện biểu tượng tạm dừng khi đang phát");
                Check(title.Text == Path.GetFileNameWithoutExtension(fixtures.Audio) &&
                      video.Visibility == Visibility.Collapsed, "WPF hiện tên bài MP3");
                Check(!fullscreen.IsEnabled, "Toàn màn hình chỉ khả dụng với MP4");
                var repeatKey = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, Key.Space)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                ((Button)window.FindName("RepeatButton")).RaiseEvent(repeatKey);
                Check(!repeatKey.Handled, "Space trên nút lặp được chuyển cho nút xử lý");
                PressKey(Key.Space);
                await WaitFor(() => player.State == LibVLCSharp.Shared.VLCState.Paused, "Space tạm dừng");
                Check(ReferenceEquals(play.Content, window.FindResource("PlayIcon")), "Hiện biểu tượng phát khi tạm dừng");
                var seek = (Slider)window.FindName("Seek");
                await WaitFor(() => seek.IsEnabled, "Bật thanh tua trên tệp có thể tua");
                var rail = (System.Windows.Controls.Primitives.Track)seek.Template.FindName("PART_Track", seek);
                Check(rail.Maximum == seek.Maximum, "Thanh tua mới dùng đúng giới hạn thời gian");
                var preview = (System.Windows.Controls.Primitives.Popup)window.FindName("SeekPreview");
                var previewTime = (TextBlock)window.FindName("SeekPreviewTime");
                var feedback = (Border)window.FindName("PlaybackFeedback");
                var feedbackText = (TextBlock)window.FindName("FeedbackText");
                var timeBeforeHover = player.Time;
                var expectedPreview = MediaTime.Format(TimeSpan.FromSeconds(rail.ValueFromPoint(Mouse.GetPosition(rail))));
                seek.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                Check(preview.IsOpen && preview.PlacementTarget == seek && previewTime.Text == expectedPreview &&
                      player.Time == timeBeforeHover, "Rê chuột hiện mốc trên thanh tua và giữ vị trí đang phát");
                seek.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
                Check(!preview.IsOpen, "Rời thanh tua ẩn mốc xem trước");
                seek.Value = 1.30;
                await WaitFor(() => Math.Abs(player.Time - 1300) <= 120, "Tua đến mốc 1,30 giây");
                await WaitFor(() => feedback.Opacity > 0 && feedbackText.Text == "00:00:01", "Hiện phản hồi khi tua bằng thanh");
                PressKey(Key.Left);
                await WaitFor(() => Math.Abs(player.Time) <= 120 && seek.Value <= .12,
                    "Mũi tên trái tua về đầu tệp và cập nhật thanh tua");
                Check(feedbackText.Text == "00:00:00", "Tua bằng phím hiện mốc mới");
                seek.Value = 1.30;
                await WaitFor(() => Math.Abs(player.Time - 1300) <= 120, "Khôi phục vị trí phát sau khi tua bằng phím");
                PressKey(Key.Space);
                await WaitFor(() => player.IsPlaying, "Space phát tiếp");
                var volume = (Slider)window.FindName("Volume");
                volume.Value = 35;
                PressKey(Key.Up);
                Check(volume.Value == 40, "Mũi tên lên tăng âm lượng 5 điểm phần trăm");
                Check(feedbackText.Text == "Âm lượng 40%", "Hiện mức âm lượng mới khi chỉnh bằng phím");
                PressKey(Key.Down);
                await WaitFor(() => volume.Value == 35 && Math.Abs(player.Volume - 35) <= 2,
                    "Mũi tên xuống giảm âm lượng 5 điểm phần trăm");
                Invoke(window, "VolumeButton");
                await WaitFor(() => player.Volume == 0, "Biểu tượng loa tắt tiếng");
                Invoke(window, "VolumeButton");
                await WaitFor(() => Math.Abs(player.Volume - 35) <= 2, "Biểu tượng loa khôi phục âm lượng");
                await WaitFor(() => list.SelectedIndex == 1 && player.VoutCount > 0, "MP3 tự chuyển sang MP4 có đầu ra video");
                Check(video.Visibility == Visibility.Visible, "Vùng MP4 hiện");
                theme.SelectedIndex = 0;
                Check(player.VoutCount > 0 && list.SelectedIndex == 1, "Đổi giao diện khi đang phát không ngắt video");
                theme.SelectedIndex = 1;
                var overlay = (Grid)window.FindName("FullscreenOverlay");
                await WaitFor(() => overlay.IsVisible && overlay.Children.Contains(feedback), "Hiện lớp điều khiển và phản hồi trên video ở cửa sổ thường");
                ClickVideo();
                await WaitFor(() => player.State == LibVLCSharp.Shared.VLCState.Paused, "Bấm vào video để tạm dừng");
                ClickVideo();
                await WaitFor(() => player.IsPlaying, "Bấm lại vào video để phát tiếp");
                ClickVideo();
                await WaitFor(() => player.State == LibVLCSharp.Shared.VLCState.Paused, "Tạm dừng MP4 để kiểm tra toàn màn hình");
                var cursorIdle = Stopwatch.StartNew();
                MoveOverVideo();
                await WaitFor(() => overlay.Cursor == Cursors.None, "Tự ẩn con trỏ trên video trong cửa sổ thường");
                Check(cursorIdle.Elapsed >= TimeSpan.FromSeconds(1.95), "Con trỏ chỉ ẩn sau khoảng hai giây");
                MoveOverVideo();
                Check(overlay.Cursor != Cursors.None, "Di chuột hiện lại con trỏ");
                var pausedTime = player.Time;
                var controls = (Border)window.FindName("PlaybackControls");
                var windowedControls = (Grid)window.FindName("WindowedControls");
                var mainVideoHost = (Grid)window.FindName("MainVideoHost");
                var popoutButton = (Button)window.FindName("PopoutButton");
                var outputHandle = player.Hwnd;
                Invoke(popoutButton);
                await WaitFor(() => Window.GetWindow(video) is VideoPopoutWindow { IsVisible: true } floating &&
                                    Window.GetWindow(overlay)?.Owner == floating && overlay.Children.Contains(controls),
                    "Mở video và thanh điều khiển trong cửa sổ nổi");
                var popup = (VideoPopoutWindow)Window.GetWindow(video)!;
                Check(popup.Topmost && popup.Owner is null && popup.ResizeMode == ResizeMode.CanResize,
                    "Cửa sổ nổi ở trên các cửa sổ khác, di chuyển và đổi kích thước riêng");
                Check(player.Hwnd == outputHandle && player.VoutCount > 0 && player.Time == pausedTime &&
                      player.State == LibVLCSharp.Shared.VLCState.Paused,
                    "Cửa sổ nổi giữ đầu ra, vị trí và trạng thái phát");
                Check(ReferenceEquals(popoutButton.Content, window.FindResource("ReturnVideoIcon")), "Hiện biểu tượng đưa video về");
                var newLeft = popup.Left - 30;
                popup.Left = newLeft;
                popup.Width = popup.MaxWidth + 100;
                popup.Height = popup.MaxHeight + 100;
                popup.UpdateLayout();
                Check(Math.Abs(popup.Left - newLeft) <= 1 && popup.ActualWidth <= popup.MaxWidth + 1 &&
                      popup.ActualHeight <= popup.MaxHeight + 1, "Di chuyển và giới hạn kích thước cửa sổ nổi");
                window.WindowState = WindowState.Minimized;
                await WaitFor(() => !window.IsActive && popup.IsVisible && Window.GetWindow(video) == popup,
                    "Thu nhỏ MP34 vẫn hiển thị cửa sổ nổi");
                popup.Close();
                await WaitFor(() => !popup.IsVisible && mainVideoHost.Children.Contains(video) &&
                                    Window.GetWindow(overlay)?.Owner == window && windowedControls.Children.Contains(controls) &&
                                    window.WindowState == WindowState.Normal,
                    "Đóng cửa sổ nổi đưa video và thanh điều khiển về cửa sổ chính");

                Invoke(window, "FullscreenButton");
                await WaitFor(() => overlay.Children.Contains(controls) && controls.IsVisible, "Hiện cùng thanh điều khiển trong video");
                Check(ReferenceEquals(fullscreen.Content, window.FindResource("ExitFullscreenIcon")), "Dùng biểu tượng thoát toàn màn hình");
                var videoPanel = (Border)window.FindName("VideoPanel");
                await WaitFor(() => Math.Abs(videoPanel.ActualWidth - SystemParameters.PrimaryScreenWidth) <= 1 &&
                                    Math.Abs(videoPanel.ActualHeight - SystemParameters.PrimaryScreenHeight) <= 1,
                    "Vùng video phủ toàn màn hình chính");
                await WaitFor(() => Math.Abs(overlay.ActualWidth - videoPanel.ActualWidth) <= 1 &&
                                    Math.Abs(overlay.ActualHeight - videoPanel.ActualHeight) <= 1,
                    "Lớp nhận chuyển động chuột phủ vùng video");
                Check(window.WindowStyle == WindowStyle.None && player.VoutCount > 0 &&
                      player.State == LibVLCSharp.Shared.VLCState.Paused && player.Time == pausedTime,
                    "Vào toàn màn hình giữ vị trí và đầu ra video");
                await WaitFor(() => !controls.IsVisible, "Tự ẩn thanh điều khiển khi chuột đứng yên");
                var idle = Stopwatch.StartNew();
                MoveOverVideo();
                Check(controls.IsVisible && overlay.Cursor != Cursors.None, "Di chuột hiện lại thanh điều khiển và con trỏ");
                await WaitFor(() => !controls.IsVisible && overlay.Cursor == Cursors.None,
                    "Ẩn lại thanh điều khiển và con trỏ sau khi hiện");
                Check(idle.Elapsed >= TimeSpan.FromSeconds(1.95), "Giữ thanh điều khiển khoảng hai giây khi chuột đứng yên");
                overlay.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
                Check(overlay.Cursor != Cursors.None, "Rời vùng video khôi phục con trỏ");
                PressKey(Key.Escape);
                Check(window.WindowState == WindowState.Normal && windowedControls.Children.Contains(controls) && controls.IsVisible,
                    "Esc khôi phục cửa sổ khi thanh điều khiển đang ẩn");
                window.WindowState = WindowState.Maximized;
                PressKey(Key.F11);
                await WaitFor(() => overlay.Children.Contains(controls) && controls.IsVisible, "F11 bật toàn màn hình");
                Invoke(popoutButton);
                await WaitFor(() => popup.IsVisible && Window.GetWindow(overlay)?.Owner == popup && window.WindowStyle == WindowStyle.SingleBorderWindow,
                    "Mở cửa sổ nổi từ chế độ toàn màn hình");
                Invoke(fullscreen);
                await WaitFor(() => !popup.IsVisible && Window.GetWindow(overlay)?.Owner == window && window.WindowStyle == WindowStyle.None,
                    "Chuyển trực tiếp từ cửa sổ nổi sang toàn màn hình");
                Invoke(window, "FullscreenButton");
                await WaitFor(() => windowedControls.Children.Contains(controls), "Biểu tượng thoát khôi phục thanh điều khiển");
                Check(window.WindowState == WindowState.Maximized && window.WindowStyle == WindowStyle.SingleBorderWindow,
                    "Thoát toàn màn hình khôi phục trạng thái phóng to");
                Invoke(window, "PlayButton");
                await WaitFor(() => player.IsPlaying, "Phát tiếp MP4 sau khi khôi phục cửa sổ");
                PressKey(Key.F11);
                await WaitFor(() => list.SelectedIndex == 2 && player.IsPlaying, "MP4 tự chuyển sang MP3");
                Check(windowedControls.Children.Contains(controls) && !fullscreen.IsEnabled,
                    "Trở về giao diện thường khi chuyển sang MP3");
                var repeat = (Button)window.FindName("RepeatButton");
                await ChangeRepeat("Lặp danh sách");
                await ChangeRepeat("Lặp một bài");
                Check(ReferenceEquals(repeat.Content, window.FindResource("RepeatOneIcon")), "Biểu tượng lặp một bài có số 1");
                await WaitFor(() => player.Time >= 1300, "Bài cuối đang phát trước khi lặp");
                await WaitFor(() => list.SelectedIndex == 2 && player.IsPlaying && player.Time is >= 0 and < 600,
                    "Lặp một bài phát lại bài cuối từ đầu");
                await ChangeRepeat("Tắt lặp");
                await ChangeRepeat("Lặp danh sách");
                await WaitFor(() => list.SelectedIndex == 0 && player.IsPlaying, "Lặp danh sách quay lại bài đầu");
                await ChangeRepeat("Lặp một bài");
                await ChangeRepeat("Tắt lặp");
                await WaitFor(() => status.Text.Contains("Đã hết"), "Tắt lặp dừng cuối danh sách");

                async Task ChangeRepeat(string label)
                {
                    Invoke(repeat);
                    await WaitFor(() => Equals(repeat.ToolTip, label), $"Đổi chế độ lặp sang {label}");
                }

                var panel = await OpenPlaylistPanel(window);
                var playlists = (ItemsControl)panel.FindName("Playlists");
                var playlistFiles = (ListBox)panel.FindName("Files");
                Check(Window.GetWindow(panel) == window, "Khung playlist thuộc cửa sổ chính");
                Check(playlists.Items.Count == 1, "Danh sách đọc playlist đã lưu");
                Check(!list.IsVisible && !playlistFiles.IsVisible, "Ẩn danh sách bài khi xem các playlist");
                await SetPlaylistName(window, panel, "CreateButton", "Playlist mới");
                await WaitFor(() => playlistFiles.IsVisible && playlistFiles.Items.Count == 0, "Tạo và mở playlist mới");
                await SetPlaylistName(window, panel, "RenameButton", "Playlist đã đổi tên");
                await WaitFor(() => panel.OpenedPlaylist?.Name == "Playlist đã đổi tên", "Đổi tên playlist");
                Invoke(panel, "BackButton");
                await WaitFor(() => playlists.IsVisible && !playlistFiles.IsVisible, "Mũi tên quay về danh sách playlist");
                Check(playlists.Items.Count == 2, "Danh sách hiện cả playlist vừa lưu");
                await OpenPlaylist(panel, 0);
                Check(playlistFiles.Items.Count == 5, "Chọn playlist hiện đúng các bài");
                playlistFiles.SelectedIndex = 3;
                Invoke(panel, "DownButton");
                await WaitFor(() => playlistFiles.SelectedIndex == 4, "Sắp xếp tệp trong playlist");
                Invoke(panel, "RemoveButton");
                await WaitFor(() => playlistFiles.Items.Count == 4, "Bỏ tệp khỏi playlist");
                Check(File.Exists(fixtures.SecondAudio), "Bỏ tệp khỏi playlist giữ tệp gốc");
                playlistFiles.SelectedIndex = 0;
                Invoke(window, "PlayButton");
                await WaitFor(() => title.Text == Path.GetFileNameWithoutExtension(fixtures.Audio) && player.IsPlaying,
                    "Nút phát dùng playlist đang mở và bỏ qua tệp không đọc được");
                Check(playlistFiles.SelectedIndex == 2 && status.Text.Contains(playlist.Name), "Đánh dấu bài playlist đang phát");
                Check(((TextBlock)window.FindName("PlaybackError")).Visibility == Visibility.Visible, "Có thông báo lỗi phát");
                Invoke(window, "FolderFilesButton");
                await WaitFor(() => list.IsVisible && !panel.IsVisible, "Chọn Tệp trong thư mục để hiện lại danh sách thư mục");
                Check(list.Items.Cast<MediaItem>().Select(item => item.Path).SequenceEqual([fixtures.Audio, fixtures.Video, fixtures.SecondAudio]),
                    "Giữ nguyên danh sách tệp trong thư mục");
                await WaitFor(() => video.Visibility == Visibility.Visible && player.VoutCount > 0, "Đổi danh sách xem vẫn phát theo playlist");
                Check(list.SelectedIndex == 2, "Phát playlist không đổi lựa chọn của thư mục");
                await OpenPlaylistPanel(window);
                Check(playlists.IsVisible && !playlistFiles.IsVisible, "Bấm Playlist luôn mở danh sách playlist đã lưu");
                Invoke(window, "PlayButton");
                await WaitFor(() => player.State == LibVLCSharp.Shared.VLCState.Paused && seek.IsEnabled,
                    "Tạm dừng video để lưu phiên phát");
                seek.Value = 1.18;
                await WaitFor(() => Math.Abs(player.Time - 1180) <= 120, "Video ở vị trí lưu gần 1,18 giây");

                void PressKey(Key key) => window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(window), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                void ClickVideo() => overlay.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                    { RoutedEvent = Mouse.MouseUpEvent });
                void MoveOverVideo() => overlay.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
                    { RoutedEvent = Mouse.PreviewMouseMoveEvent });
            }
            finally { window.Close(); }

            var saved = new PlaybackSessionStore(data).Load();
            Check(saved.Folder == fixtures.Folder && saved.Track == fixtures.Video && saved.PlaylistName == playlist.Name &&
                  Math.Abs(saved.PositionMilliseconds - 1180) <= 120, "Đóng ứng dụng lưu phiên phát gần nhất");
            var reopened = new MainWindow(data);
            reopened.Show();
            try
            {
                var theme = (ComboBox)reopened.FindName("ThemePicker");
                Check(theme.SelectedIndex == 1, "Tải lại giao diện tối khi mở lại cửa sổ");
                theme.SelectedIndex = 0;
                Check(!new AppearanceStore(data).LoadDark(), "Chuyển về giao diện sáng qua cửa sổ");
                var restoredFiles = (ListBox)reopened.FindName("Files");
                var restoredStatus = (TextBlock)reopened.FindName("Status");
                var restoredPlayer = ((LibVLCSharp.WPF.VideoView)reopened.FindName("Video")).MediaPlayer!;
                await WaitFor(() => restoredFiles.Items.Count == 3 && restoredFiles.SelectedIndex == 1 &&
                                    restoredStatus.Text.Contains("Sẵn sàng phát tiếp"), "Khôi phục thư mục và chọn video lần trước");
                Check(!restoredPlayer.IsPlaying, "Mở lại chờ người dùng bấm phát");
                Invoke(reopened, "PlayButton");
                await WaitFor(() => restoredPlayer.IsPlaying && restoredPlayer.Time > 0, "Video tiếp tục phát");
                Check(restoredPlayer.Time >= saved.PositionMilliseconds - 160, "Video bắt đầu gần vị trí đã lưu");
                Check(restoredStatus.Text.Contains(playlist.Name), "Phát tiếp trong đúng hàng đợi playlist");
                var panel = await OpenPlaylistPanel(reopened);
                var playlists = (ItemsControl)panel.FindName("Playlists");
                await OpenPlaylist(panel, 0);
                var items = ((ListBox)panel.FindName("Files")).Items.Cast<MediaItem>().ToArray();
                Check(playlists.Items.Cast<Playlist>().Select(saved => saved.Name).SequenceEqual([playlist.Name, "Playlist đã đổi tên"]) &&
                      items.Select(item => item.Path).SequenceEqual([bad, missing, fixtures.Audio, fixtures.Video]),
                    "WPF khôi phục tên playlist, tệp và thứ tự");
            }
            finally { reopened.Close(); }

            new PlaybackSessionStore(data).Save(saved with { Track = missing });
            var missingTrackWindow = new MainWindow(data);
            missingTrackWindow.Show();
            try
            {
                var files = (ListBox)missingTrackWindow.FindName("Files");
                await WaitFor(() => files.Items.Count == 3, "Khôi phục thư mục khi bài đã bị chuyển đi");
                Check(files.SelectedIndex == -1, "Bài đã mất không chọn nhầm tệp khác");
            }
            finally { missingTrackWindow.Close(); }

            foreach (var path in new[] { fixtures.Audio, fixtures.Video })
            {
                var single = new MainWindow(data) { StartupFile = path };
                single.Show();
                try
                {
                    var list = (ListBox)single.FindName("Files");
                    var video = (LibVLCSharp.WPF.VideoView)single.FindName("Video");
                    var status = (TextBlock)single.FindName("Status");
                    await WaitFor(() => video.MediaPlayer is { IsPlaying: true, Length: > 0 },
                        "Tự phát tệp MP3 hoặc MP4 nhận khi khởi động");
                    Check(list.Items.Cast<MediaItem>().Select(item => item.Path).SequenceEqual([path]),
                        "Chỉ nạp tệp được yêu cầu dù cùng thư mục có tệp khác");
                    await WaitFor(() => status.Text == "Đã hết danh sách phát.",
                        "Dừng sau tệp đã chọn");
                }
                finally { single.Close(); }

                var session = new PlaybackSessionStore(data).Load();
                Check(session.Folder is null && session.PlaylistName is null && session.Track == path,
                    "Lưu phiên cho tệp riêng lẻ");
            }

            var restoredSingle = new MainWindow(data);
            restoredSingle.Show();
            try
            {
                var list = (ListBox)restoredSingle.FindName("Files");
                await WaitFor(() => list.SelectedItem is MediaItem item && item.Path == fixtures.Video,
                    "Khôi phục tệp riêng lẻ trong danh sách");
            }
            finally { restoredSingle.Close(); }

            var languageData = Path.Combine(root, "language-settings");
            var vietnamese = new MainWindow(languageData);
            vietnamese.Show();
            try
            {
                var languages = (ComboBox)vietnamese.FindName("LanguagePicker");
                Check(languages.SelectedIndex == 0, "Cửa sổ mặc định chọn tiếng Việt");
                languages.SelectedIndex = 1;
                Check(new AppearanceStore(languageData).LoadEnglish() &&
                      ((TextBlock)vietnamese.FindName("Status")).Text.Contains("Mở lại MP34"),
                    "Chọn English lưu ngôn ngữ và báo mở lại");
            }
            finally { vietnamese.Close(); }

            var english = new MainWindow(languageData);
            english.Show();
            try
            {
                var languages = (ComboBox)english.FindName("LanguagePicker");
                Check(languages.SelectedIndex == 1 && Equals(((Button)english.FindName("SearchButton")).Content, "Search") &&
                      ((TextBlock)english.FindName("Status")).Text == "Ready",
                    "Mở lại MP34 dùng giao diện tiếng Anh");
                Check(UiText.Format("VolumeFeedback", 35) == "Volume 35%", "Dịch nội dung có tham số sang tiếng Anh");
                var export = new ExportWindow(MediaExporter.Discover(), null, _ => null);
                Check(export.Title == "Trim and export media", "Hộp thoại xuất hiển thị tiếng Anh");
                export.Close();
                languages.SelectedIndex = 0;
                Check(!new AppearanceStore(languageData).LoadEnglish(), "Có thể chọn lại tiếng Việt");
            }
            finally { english.Close(); }

            Console.WriteLine("PASS: WPF tự phát tệp MP3 và MP4 riêng lẻ, dừng khi hết và khôi phục phiên phát.");
            Console.WriteLine("PASS: WPF phát toàn màn hình, điều hướng playlist và khôi phục thư mục, bài cùng vị trí phát.");
        }

        async Task<PlaylistPanel> OpenPlaylistPanel(Window owner)
        {
            Invoke(owner, "PlaylistsButton");
            var host = (ContentControl)owner.FindName("PlaylistHost");
            await WaitFor(() => host.IsVisible && host.Content is PlaylistPanel &&
                                ((FrameworkElement)((PlaylistPanel)host.Content).FindName("PlaylistIndex")).IsVisible,
                "Mở danh sách playlist trong cửa sổ chính");
            return (PlaylistPanel)host.Content;
        }

        async Task OpenPlaylist(PlaylistPanel panel, int index)
        {
            var playlists = (ItemsControl)panel.FindName("Playlists");
            ContentPresenter? container = null;
            await WaitFor(() => (container = playlists.ItemContainerGenerator.ContainerFromIndex(index) as ContentPresenter) is not null,
                "Hiện mục để chọn playlist");
            container!.ApplyTemplate();
            var button = (Button)playlists.ItemTemplate.FindName("OpenPlaylistButton", container);
            Invoke(button);
            await WaitFor(() => ReferenceEquals(panel.OpenedPlaylist, playlists.Items[index]), "Mở các bài trong playlist");
        }

        async Task SetPlaylistName(Window owner, PlaylistPanel panel, string button, string name)
        {
            Invoke(panel, button);
            NameWindow? dialog = null;
            await WaitFor(() => (dialog = owner.OwnedWindows.OfType<NameWindow>().SingleOrDefault(window => window.IsVisible)) is not null,
                "Mở hộp thoại nhập tên playlist");
            try
            {
                ((TextBox)dialog!.FindName("Input")).Text = name;
                Invoke(dialog, "SaveButton");
                await WaitFor(() => !dialog.IsVisible, "Lưu tên playlist");
            }
            finally { if (dialog!.IsVisible) dialog.Close(); }
        }
    }

    private static void Invoke(FrameworkElement element, string name) => Invoke((Button)element.FindName(name));

    private static void Invoke(Button button)
    {
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
    }

    private static async Task WaitFor(Func<bool> condition, string label)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.Elapsed < TimeSpan.FromSeconds(12))
            await Task.Delay(45);
        Check(condition(), label);
    }

    private static async Task Encode(string ffmpeg, params string[] args)
    {
        var settings = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-v", "error", "-nostdin" }.Concat(args))
            settings.ArgumentList.Add(arg);
        using var process = Process.Start(settings)!;
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var message = await errors;
        Check(process.ExitCode == 0, $"Sinh tệp thử: {message}");
    }

    private static async Task ExpectError<T>(Func<Task> action, string? message = null) where T : Exception
    {
        try { await action(); }
        catch (T ex) when (message is null || ex.Message.Contains(message, StringComparison.OrdinalIgnoreCase)) { return; }
        throw new InvalidOperationException($"Thiếu lỗi mong đợi: {typeof(T).Name} {message}");
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void Check(bool condition, string label)
    {
        if (!condition)
            throw new InvalidOperationException(label);
    }

    private sealed class CallbackProgress(Action<double> callback) : IProgress<double>
    {
        public bool Reported { get; private set; }

        public void Report(double value)
        {
            Reported = true;
            callback(value);
        }
    }

}
