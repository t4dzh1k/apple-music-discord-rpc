using Windows.Media.Control;
using AppleMusicRpc.Core;

namespace AppleMusicRpc.Services;

public sealed class MediaService
{
    private GlobalSystemMediaTransportControlsSessionManager? manager;
    private GlobalSystemMediaTransportControlsSession? session;
    public string SourceId { get; private set; } = "—";

    public async Task<TrackInfo?> ReadAsync(CancellationToken token = default)
    {
        manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(token);
        // Never accidentally publish Spotify, a browser or another media application.
        var candidates = manager.GetSessions().Where(s => IsAppleMusic(s.SourceAppUserModelId)).ToList();
        var next = candidates.FirstOrDefault(s => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                   ?? candidates.FirstOrDefault();
        if (next is null)
        {
            session = null;
            SourceId = "—";
            return null;
        }
        session = next;
        SourceId = session.SourceAppUserModelId;
        var properties = await session.TryGetMediaPropertiesAsync().AsTask(token);
        if (string.IsNullOrWhiteSpace(properties.Title)) return null;
        var playbackStatus = session.GetPlaybackInfo()?.PlaybackStatus;
        if (playbackStatus is GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped)
            return null;
        var playing = playbackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var timeline = session.GetTimelineProperties();
        var now = DateTimeOffset.UtcNow;
        var position = timeline.Position - timeline.StartTime;
        var sinceUpdate = now - timeline.LastUpdatedTime;
        if (playing && sinceUpdate > TimeSpan.Zero && sinceUpdate < TimeSpan.FromDays(1)) position += sinceUpdate;
        var (artist, album) = ParseMetadata(properties.Artist, properties.AlbumTitle);
        return new(properties.Title, artist, album, playing, position,
            timeline.EndTime - timeline.StartTime, now);
    }

    public static (string Artist, string Album) ParseMetadata(string artist, string album)
    {
        // Apple Music for Windows places "artist — album" in Artist on some releases.
        if (string.IsNullOrWhiteSpace(album))
        {
            var split = artist.IndexOf(" — ", StringComparison.Ordinal);
            if (split > 0) return (artist[..split].Trim(), artist[(split + 3)..].Trim());
        }
        return (artist, album);
    }

    public static bool IsAppleMusic(string source) =>
        source.StartsWith("AppleInc.AppleMusic", StringComparison.OrdinalIgnoreCase) ||
        source.Equals("AppleMusic.exe", StringComparison.OrdinalIgnoreCase) ||
        source.Equals("AppleMusic", StringComparison.OrdinalIgnoreCase) ||
        source.Equals("iTunes.exe", StringComparison.OrdinalIgnoreCase);

}
