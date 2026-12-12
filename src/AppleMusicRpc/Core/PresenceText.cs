using System.Globalization;
using System.Text.RegularExpressions;

namespace AppleMusicRpc.Core;

public static class PresenceText
{
    private static readonly Regex Token = new(@"\{([a-z_]+)\}", RegexOptions.IgnoreCase);
    private static readonly Regex SingleSuffix = new(@"\s*[-–—]+\s*Single\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public static readonly string[] Tokens = ["title", "artist", "album", "release_date", "release_year",
        "genre", "duration", "position", "remaining", "status", "track_number"];

    public static IEnumerable<string> Templates(AppSettings settings) =>
        [settings.NameTemplate, settings.DetailsTemplate, settings.StateTemplate, settings.LargeTextTemplate, settings.SmallTextTemplate,
            settings.ButtonTemplate, settings.SecondButtonTemplate];

    public static bool NeedsCatalog(AppSettings settings) => settings.ShowArtwork || settings.ShowButton ||
        Templates(settings).Any(t => Token.Matches(t ?? "").Any(m =>
            m.Groups[1].Value.ToLowerInvariant() is "release_date" or "release_year" or "genre" or "track_number"));

    public static string? UnknownToken(string? template) => Token.Matches(template ?? "")
        .Select(m => m.Groups[1].Value.ToLowerInvariant()).FirstOrDefault(name => !Tokens.Contains(name));

    public static string Render(string? template, TrackInfo track, CatalogMatch? catalog, DateTimeOffset now, bool hideSingleAlbum = true)
    {
        var position = track.CurrentPosition(now);
        var remaining = track.Duration > position ? track.Duration - position : TimeSpan.Zero;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = track.Title,
            ["artist"] = string.IsNullOrWhiteSpace(track.Artist) ? "Unknown artist" : track.Artist,
            ["album"] = AlbumText(track, catalog, hideSingleAlbum),
            ["release_date"] = catalog?.ReleaseDate?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? "—",
            ["release_year"] = catalog?.ReleaseDate?.ToString("yyyy", CultureInfo.InvariantCulture) ?? "—",
            ["genre"] = string.IsNullOrWhiteSpace(catalog?.Genre) ? "—" : catalog.Genre,
            ["track_number"] = catalog?.TrackNumber?.ToString(CultureInfo.InvariantCulture) ?? "—",
            ["duration"] = track.Duration > TimeSpan.Zero ? FormatTime(track.Duration) : "—",
            ["position"] = FormatTime(position),
            ["remaining"] = FormatTime(remaining),
            ["status"] = track.IsPlaying ? "Playing" : "Paused"
        };
        // One substitution pass keeps braces inside song metadata literal.
        var result = Token.Replace(template ?? "", m => values.GetValueOrDefault(m.Groups[1].Value, m.Value));
        return Regex.Replace(result, @"\s+", " ").Trim();
    }

    private static string AlbumText(TrackInfo track, CatalogMatch? catalog, bool hideSingleAlbum)
    {
        var album = track.Album.Trim();
        if (hideSingleAlbum)
        {
            if (SingleSuffix.IsMatch(album)) return "";
            var release = catalog?.ReleaseName ?? "";
            var suffix = SingleSuffix.Match(release);
            // A single's artwork can also be used for a song from a real album.
            // Hide only the current release, never that real album's name.
            if (suffix.Success && (album.Length == 0 ||
                album.Equals(release[..suffix.Index].Trim(), StringComparison.OrdinalIgnoreCase))) return "";
        }
        return album.Length == 0 ? "—" : track.Album;
    }

    public static string FormatTime(TimeSpan value) => value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss") : value.ToString(@"m\:ss");
    public static bool IsWebUrl(string? value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme is "https" or "http" && !string.IsNullOrWhiteSpace(uri.Host);
}
