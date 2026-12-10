using System.IO;
using System.Text.Json;

namespace AmAnh;

internal sealed record PlaybackSession(string? Folder, string? Track, string? PlaylistName, long PositionMilliseconds);

internal sealed class PlaybackSessionStore(string folder)
{
    private readonly string _path = Path.Combine(folder, "session.json");

    public PlaybackSession Load()
    {
        try
        {
            using var stream = File.OpenRead(_path);
            if (JsonSerializer.Deserialize<PlaybackSession>(stream) is { } session)
            {
                var maximum = TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerMillisecond;
                return session with { PositionMilliseconds = Math.Clamp(session.PositionMilliseconds, 0, maximum) };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new(null, null, null, 0);
    }

    public void Save(PlaybackSession session)
    {
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $".session-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = File.Create(temp))
                JsonSerializer.Serialize(stream, session);
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
