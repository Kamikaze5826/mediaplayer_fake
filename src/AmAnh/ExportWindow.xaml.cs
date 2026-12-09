using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace AmAnh;

public partial class ExportWindow : Window
{
    private sealed record FormatOption(ExportFormat Value, string Label);
    private readonly MediaExporter _exporter;
    private readonly string? _initial;
    private readonly Func<string, TimeSpan?> _currentTime;
    private MediaInfo? _info;
    private CancellationTokenSource? _probe;
    private CancellationTokenSource? _job;
    private bool _closeRequested;

    public ExportWindow(MediaExporter exporter, string? initial, Func<string, TimeSpan?> currentTime)
    {
        _exporter = exporter;
        _initial = initial;
        _currentTime = currentTime;
        InitializeComponent();
        Format.DisplayMemberPath = nameof(FormatOption.Label);
    }

    private async void WindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_initial is not null)
            await LoadSourceAsync(_initial);
        else
            Status.Text = "Chọn tệp MP3 hoặc MP4 để đặt mốc cắt.";
    }

    private async void Browse(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "Chọn tệp nguồn", Filter = "MP3 và MP4|*.mp3;*.mp4" };
        if (picker.ShowDialog(this) == true)
            await LoadSourceAsync(picker.FileName);
    }

    private async Task LoadSourceAsync(string source)
    {
        _probe?.Cancel();
        using var probe = new CancellationTokenSource();
        _probe = probe;
        Source.Text = source;
        _info = null;
        SourceLength.Text = "";
        Start.Text = End.Text = "";
        Format.ItemsSource = null;
        Format.IsEnabled = ExportButton.IsEnabled = false;
        ProgressBar.Value = 0;
        Status.Text = "Đang đọc thông tin tệp…";
        try
        {
            var info = await _exporter.ProbeAsync(source, probe.Token);
            probe.Token.ThrowIfCancellationRequested();
            _info = info;
            SourceLength.Text = $"Thời lượng nguồn: {MediaTime.Format(info.Duration, true)}";
            var videoFile = Path.GetExtension(source).Equals(".mp4", StringComparison.OrdinalIgnoreCase);
            Format.ItemsSource = videoFile
                ? new[] { new FormatOption(ExportFormat.Video, "Cắt MP4 (chính xác)"), new FormatOption(ExportFormat.Audio, "Tách âm thanh thành MP3") }
                : new[] { new FormatOption(ExportFormat.Audio, "Cắt MP3") };
            Format.IsEnabled = true;
            Start.Text = "00:00:00.000";
            End.Text = MediaTime.Format(info.Duration, true);
            Format.SelectedIndex = 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!probe.IsCancellationRequested)
                Status.Text = $"Không đọc được tệp nguồn: {ex.Message}";
        }
        finally
        {
            if (_probe == probe)
                _probe = null;
        }
    }

    private void UseStart(object sender, RoutedEventArgs e) => UsePosition(Start);
    private void UseEnd(object sender, RoutedEventArgs e) => UsePosition(End);

    private void UsePosition(TextBox box)
    {
        if (_currentTime(Source.Text) is { } time && _info is not null)
            box.Text = MediaTime.Format(time <= _info.Duration ? time : _info.Duration, true);
        else
            Status.Text = "Chỉ lấy được vị trí phát khi tệp nguồn đang phát hoặc đang tạm dừng.";
    }

    private void RangeChanged(object sender, TextChangedEventArgs e) => UpdateRange();
    private void FormatChanged(object sender, SelectionChangedEventArgs e) => UpdateRange();

    private bool TryGetRange(out TimeSpan start, out TimeSpan end)
    {
        start = end = default;
        return _info is not null && MediaTime.TryParse(Start.Text, out start) && MediaTime.TryParse(End.Text, out end) &&
               start >= TimeSpan.Zero && end > start && end <= _info.Duration;
    }

    private void UpdateRange()
    {
        if (ExportButton is null || _info is null)
        {
            if (ClipLength is not null)
                ClipLength.Text = "Độ dài đoạn: —";
            return;
        }
        var valid = TryGetRange(out var start, out var end);
        ClipLength.Text = valid ? $"Độ dài đoạn: {MediaTime.Format(end - start, true)}" : "Độ dài đoạn: —";
        var option = Format.SelectedItem as FormatOption;
        var issue = option?.Value switch
        {
            ExportFormat.Audio when !_info.HasAudio => "Tệp nguồn không có luồng âm thanh.",
            ExportFormat.Video when !_info.HasVideo => "Tệp nguồn không có luồng hình ảnh.",
            _ => null
        };
        ExportButton.IsEnabled = valid && option is not null && issue is null && _job is null;
        Status.Text = issue ?? (valid ? "" : "Mốc bắt đầu phải nhỏ hơn mốc kết thúc và nằm trong thời lượng tệp.");
    }

    private async void Export(object sender, RoutedEventArgs e)
    {
        if (!TryGetRange(out var start, out var end) || Format.SelectedItem is not FormatOption option || _job is not null)
            return;
        var extension = option.Value == ExportFormat.Video ? ".mp4" : ".mp3";
        var picker = new SaveFileDialog
        {
            Title = "Lưu tệp đã xuất",
            Filter = $"{extension[1..].ToUpperInvariant()}|*{extension}",
            DefaultExt = extension,
            FileName = Path.GetFileNameWithoutExtension(Source.Text) + "-cat" + extension,
            AddExtension = true,
            OverwritePrompt = false
        };
        if (picker.ShowDialog(this) != true)
            return;
        if (Path.GetFullPath(Source.Text).Equals(Path.GetFullPath(picker.FileName), StringComparison.OrdinalIgnoreCase))
        {
            Status.Text = "Chọn đường dẫn đích khác với tệp nguồn.";
            return;
        }
        var overwrite = File.Exists(picker.FileName);
        if (overwrite && MessageBox.Show(this, $"Ghi đè tệp “{Path.GetFileName(picker.FileName)}”?", "Xác nhận ghi đè",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        using var job = new CancellationTokenSource();
        _job = job;
        Inputs.IsEnabled = ExportButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        ProgressBar.Value = 0;
        Status.Text = "Đang xuất…";
        var progress = new Progress<double>(value =>
        {
            if (_job == job && !job.IsCancellationRequested)
            {
                ProgressBar.Value = value;
                Status.Text = $"Đang xuất… {value:0}%";
            }
        });

        string result;
        try
        {
            await _exporter.ExportAsync(Source.Text, picker.FileName, option.Value, start, end, overwrite, progress, job.Token);
            ProgressBar.Value = 100;
            result = $"Đã lưu: {picker.FileName}";
        }
        catch (OperationCanceledException) { result = "Đã hủy xuất."; }
        catch (Exception ex) { result = $"Xuất thất bại: {ex.Message}"; }
        _job = null;
        Inputs.IsEnabled = true;
        CancelButton.IsEnabled = false;
        UpdateRange();
        Status.Text = result;
        if (_closeRequested)
            Close();
    }

    private void CancelExport(object sender, RoutedEventArgs e) => RequestCancel();
    private void CloseDialog(object sender, RoutedEventArgs e) => Close();

    private void RequestCancel()
    {
        CancelButton.IsEnabled = false;
        Status.Text = "Đang hủy xuất và dọn tệp tạm…";
        _job?.Cancel();
    }

    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (_job is not null)
        {
            e.Cancel = true;
            _closeRequested = true;
            RequestCancel();
        }
        else
            _probe?.Cancel();
    }
}
