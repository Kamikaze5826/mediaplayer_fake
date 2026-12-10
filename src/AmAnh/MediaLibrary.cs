using System.IO;
using System.Text.Json;
using System.Globalization;

namespace AmAnh;

public sealed record Playlist(string Name, string[] Files)
{
    public override string ToString() => Name;
}

public sealed record MediaItem(string Path)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Format => System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();
}

public static class MediaLibrary
{
    public static bool Supports(string path) =>
        Path.GetExtension(path) is var extension &&
        (extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase) ||
         extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase));

    public static Task<string[]> ScanAsync(string folder, CancellationToken cancellationToken = default) =>
        Task.Run(() => Directory.EnumerateFiles(folder).Where(path =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Supports(path);
        }).OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToArray(), cancellationToken);
}

public sealed class PlaylistStore(string folder)
{
    private readonly string _path = Path.Combine(folder, "playlists.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public Playlist[] Load()
    {
        try
        {
            using var stream = File.OpenRead(_path);
            var playlists = JsonSerializer.Deserialize<Playlist[]>(stream, Options)
                ?? throw new InvalidDataException(UiText.Get("PlaylistDataEmpty"));
            if (playlists.Any(list => list is null || string.IsNullOrWhiteSpace(list.Name) ||
                                      list.Files is null || list.Files.Any(string.IsNullOrWhiteSpace)))
                throw new InvalidDataException(UiText.Get("PlaylistDataInvalid"));
            return playlists;
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
    }

    public void Save(IEnumerable<Playlist> playlists)
    {
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $".playlists-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = File.Create(temp))
                JsonSerializer.Serialize(stream, playlists, Options);
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}

internal enum RepeatMode { Off, All, One }

public sealed class PlaybackQueue(Random? random = null)
{
    private readonly Random _random = random ?? Random.Shared;
    private readonly List<int> _remaining = [];
    private readonly List<int> _history = [];
    private int _historyPosition;
    private int _count;
    public int Current { get; private set; } = -1;
    public bool Shuffle { get; private set; }
    internal RepeatMode Repeat { get; set; }

    public void Reset(int count, int current = -1)
    {
        _count = count;
        Current = current;
        _history.Clear();
        if (current >= 0)
            _history.Add(current);
        _historyPosition = _history.Count - 1;
        Refill(current);
    }

    public void SetShuffle(bool enabled)
    {
        Shuffle = enabled;
        Reset(_count, Current);
    }

    public void Select(int index)
    {
        if (index < 0 || index >= _count)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (Shuffle)
        {
            _remaining.Remove(index);
            if (Current != index || _historyPosition < 0)
            {
                var firstForward = _historyPosition + 1;
                _history.RemoveRange(firstForward, _history.Count - firstForward);
                _history.Add(index);
                _historyPosition = _history.Count - 1;
            }
        }
        Current = index;
    }

    public int Next()
    {
        if (_count == 0)
            return -1;
        if (!Shuffle)
        {
            if (Current + 1 >= _count)
                return Repeat == RepeatMode.All ? Current = 0 : -1;
            return ++Current;
        }

        if (_historyPosition + 1 < _history.Count)
            return Current = _history[++_historyPosition];
        if (_remaining.Count == 0)
            Refill(-1, Current);
        var index = _remaining[^1];
        Select(index);
        return Current;
    }

    public int Previous()
    {
        if (!Shuffle)
            return Current > 0 ? --Current : -1;
        if (_historyPosition <= 0)
            return -1;
        return Current = _history[--_historyPosition];
    }

    internal int NextAfterTrack() => Repeat == RepeatMode.One && Current >= 0 ? Current : Next();

    private void Refill(int exclude, int avoidFirst = -1)
    {
        _remaining.Clear();
        if (!Shuffle)
            return;
        _remaining.AddRange(Enumerable.Range(0, _count).Where(index => index != exclude));
        for (var i = _remaining.Count - 1; i > 0; i--)
        {
            var swap = _random.Next(i + 1);
            (_remaining[i], _remaining[swap]) = (_remaining[swap], _remaining[i]);
        }
        if (_remaining.Count > 1 && _remaining[^1] == avoidFirst)
            (_remaining[0], _remaining[^1]) = (_remaining[^1], _remaining[0]);
    }
}

public static class MediaTime
{
    public static bool TryParse(string text, out TimeSpan time)
    {
        time = default;
        var parts = text.Trim().Replace(',', '.').Split(':');
        if (parts.Length > 3)
            return false;
        double seconds = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            var last = i == parts.Length - 1;
            var style = last ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
            if (!double.TryParse(parts[i], style, CultureInfo.InvariantCulture, out var part) ||
                !double.IsFinite(part) || part < 0 || (i > 0 && part >= 60))
                return false;
            seconds = seconds * 60 + part;
        }
        if (seconds >= TimeSpan.MaxValue.TotalSeconds)
            return false;
        time = TimeSpan.FromSeconds(seconds);
        return true;
    }

    public static string Format(TimeSpan time, bool precise = false)
    {
        var whole = $"{(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
        return precise ? $"{whole}.{time.Milliseconds:000}" : whole;
    }
}
