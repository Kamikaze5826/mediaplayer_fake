using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace AmAnh;

public enum ExportFormat
{
    Video,
    Audio
}

public sealed record MediaInfo(TimeSpan Duration, bool HasVideo, bool HasAudio);

public sealed class MediaExporter(string ffmpeg, string ffprobe)
{
    public static MediaExporter Discover()
    {
        var encoder = FindTool("ffmpeg.exe");
        var probe = FindTool("ffprobe.exe");
        if (encoder is null || probe is null)
        {
            var missing = string.Join(", ", new[]
            {
                encoder is null ? "ffmpeg.exe" : null,
                probe is null ? "ffprobe.exe" : null
            }.OfType<string>());
            throw new FileNotFoundException(
                $"Thiếu {missing}. Đặt công cụ trong thư mục ffmpeg cạnh ứng dụng, hoặc thêm vào PATH.");
        }
        return new MediaExporter(encoder, probe);
    }

    private static string? FindTool(string fileName)
    {
        var folders = new[] { Path.Combine(AppContext.BaseDirectory, "ffmpeg"), AppContext.BaseDirectory }
            .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator,
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return folders.Select(folder => Path.Combine(folder.Trim('"'), fileName)).FirstOrDefault(File.Exists);
    }

    public async Task<MediaInfo> ProbeAsync(string source, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(source))
            throw new FileNotFoundException("Tệp nguồn đã bị di chuyển, xóa hoặc không thể truy cập.", source);
        var output = await RunAsync(ffprobe,
        [
            "-v", "error", "-show_entries", "format=duration:stream=codec_type:stream_disposition=attached_pic",
            "-of", "json", Path.GetFullPath(source)
        ], null, cancellationToken).ConfigureAwait(false);
        using var json = JsonDocument.Parse(output);
        var root = json.RootElement;
        if (!root.TryGetProperty("format", out var format) ||
            !format.TryGetProperty("duration", out var duration) ||
            !double.TryParse(duration.GetString(), CultureInfo.InvariantCulture, out var seconds) ||
            !double.IsFinite(seconds) || seconds <= 0 || seconds >= TimeSpan.MaxValue.TotalSeconds)
            throw new InvalidDataException("Không đọc được thời lượng tệp media.");

        var video = false;
        var audio = false;
        foreach (var stream in root.GetProperty("streams").EnumerateArray())
        {
            var kind = stream.GetProperty("codec_type").GetString();
            var attached = stream.TryGetProperty("disposition", out var disposition) &&
                           disposition.TryGetProperty("attached_pic", out var cover) && cover.GetInt32() != 0;
            video |= kind == "video" && !attached;
            audio |= kind == "audio";
        }
        return new MediaInfo(TimeSpan.FromSeconds(seconds), video, audio);
    }

    public async Task ExportAsync(string source, string destination, ExportFormat format,
        TimeSpan start, TimeSpan end, bool overwrite, IProgress<double>? progress,
        CancellationToken cancellationToken = default)
    {
        source = Path.GetFullPath(source);
        destination = Path.GetFullPath(destination);
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Chọn đường dẫn đích khác với tệp nguồn.");
        if (!Path.GetExtension(destination).Equals(format == ExportFormat.Video ? ".mp4" : ".mp3",
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Phần mở rộng tệp đích phải khớp định dạng xuất.");
        if (!overwrite && File.Exists(destination))
            throw new IOException("Tệp đích đã tồn tại. Cần xác nhận trước khi ghi đè.");
        if (!File.Exists(source))
            throw new FileNotFoundException("Tệp nguồn đã bị di chuyển, xóa hoặc không thể truy cập.", source);

        using var sourceLock = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        var info = await ProbeAsync(source, cancellationToken).ConfigureAwait(false);
        ValidateRange(start, end, info.Duration);
        if (format == ExportFormat.Audio && !info.HasAudio)
            throw new InvalidDataException("Tệp nguồn không có luồng âm thanh để xuất MP3.");
        if (format == ExportFormat.Video && !info.HasVideo)
            throw new InvalidDataException("Tệp nguồn không có luồng hình ảnh để xuất MP4.");

        var length = end - start;
        var extension = Path.GetExtension(destination);
        var temp = Path.Combine(Path.GetDirectoryName(destination)!, $".amanh-{Guid.NewGuid():N}{extension}");

        List<string> arguments =
        [
            "-hide_banner", "-loglevel", "error", "-nostats", "-nostdin", "-n", "-progress", "pipe:1",
            "-ss", Seconds(start), "-i", source, "-t", Seconds(length)
        ];
        if (format == ExportFormat.Video)
            arguments.AddRange(["-map", "0:V:0", "-map", "0:a:0?", "-c:v", "libx264",
                "-preset", "veryfast", "-crf", "20", "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2",
                "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart"]);
        else
            arguments.AddRange(["-map", "0:a:0", "-vn", "-c:a", "libmp3lame", "-q:a", "2"]);
        arguments.Add(temp);

        try
        {
            await RunAsync(ffmpeg, arguments, line =>
            {
                const string prefix = "out_time_us=";
                if (line.StartsWith(prefix, StringComparison.Ordinal) &&
                    long.TryParse(line.AsSpan(prefix.Length), CultureInfo.InvariantCulture, out var microseconds))
                    progress?.Report(Math.Clamp(microseconds / 1_000_000d / length.TotalSeconds * 100, 0, 99));
            }, cancellationToken).ConfigureAwait(false);
            var result = await ProbeAsync(temp, cancellationToken).ConfigureAwait(false);
            if (format == ExportFormat.Video ? !result.HasVideo : !result.HasAudio)
                throw new InvalidDataException("Khoảng cắt không tạo được luồng media cần xuất.");
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, destination, overwrite);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public static void ValidateRange(TimeSpan start, TimeSpan end, TimeSpan duration)
    {
        if (start < TimeSpan.Zero || end <= start || end > duration)
            throw new ArgumentException("Mốc bắt đầu phải từ 0, nhỏ hơn mốc kết thúc và nằm trong thời lượng tệp.");
    }

    private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.#######", CultureInfo.InvariantCulture);

    private static async Task<string> RunAsync(string executable, IEnumerable<string> arguments,
        Action<string>? onLine, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var settings = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            StandardOutputEncoding = System.Text.Encoding.UTF8
        };
        foreach (var argument in arguments)
            settings.ArgumentList.Add(argument);

        using var process = Process.Start(settings) ?? throw new IOException("Không khởi động được công cụ xử lý media.");
        using var registration = cancellationToken.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) when (process.HasExited) { }
        });
        var errors = process.StandardError.ReadToEndAsync();
        var output = ReadOutputAsync(process.StandardOutput, onLine);
        await Task.WhenAll(process.WaitForExitAsync(), errors, output).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            var message = (await errors.ConfigureAwait(false)).Trim();
            if (message.Length > 1500)
                message = message[..1500];
            throw new IOException($"{Path.GetFileName(executable)} gặp lỗi ({process.ExitCode}). {message}");
        }
        return await output.ConfigureAwait(false);
    }

    private static async Task<string> ReadOutputAsync(StreamReader reader, Action<string>? onLine)
    {
        if (onLine is null)
            return await reader.ReadToEndAsync().ConfigureAwait(false);
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            onLine(line);
        return "";
    }
}
