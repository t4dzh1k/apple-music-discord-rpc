using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AppleMusicRpc.Core;

namespace AppleMusicRpc.Services;

public sealed class CatalogService : IDisposable
{
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly Dictionary<string, (CatalogMatch? Match, DateTimeOffset Expires)> cache = new();

    public async Task<CatalogMatch?> FindAsync(TrackInfo track, CancellationToken token, string country = "US", string artworkMode = "Track")
    {
        var key = $"{track.Key}\u001f{country}\u001f{artworkMode}";
        if (cache.TryGetValue(key, out var cached) && cached.Expires > DateTimeOffset.UtcNow) return cached.Match;
        CatalogMatch? match = null;
        try
        {
            var term = Uri.EscapeDataString($"{track.Artist} {track.Title}");
            using var response = await http.GetAsync($"https://itunes.apple.com/search?term={term}&entity=song&media=music&limit=50&country={Uri.EscapeDataString(country)}", token);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            match = SelectMatch(json.RootElement, track, artworkMode);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            AppLog.Write("iTunes search is unavailable. Trying public Apple Music search.");
        }
        if (match is null)
        {
            try
            {
                var term = Uri.EscapeDataString($"{track.Artist} {track.Title}");
                var html = await http.GetStringAsync($"https://music.apple.com/{country.ToLowerInvariant()}/search?term={term}", token);
                match = SelectWebMatch(html, track, artworkMode);
                if (match is not null)
                {
                    // The linked release page supplies dates and genre for streaming-only music
                    // which is absent from the older iTunes Store search API.
                    try
                    {
                        var releasePage = await http.GetStringAsync(new Uri(match.TrackUrl).GetLeftPart(UriPartial.Path), token);
                        match = EnrichFromReleasePage(match, releasePage);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or RegexMatchTimeoutException)
                    { AppLog.Write("Artwork found; additional release details are unavailable."); }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException or RegexMatchTimeoutException)
            { AppLog.Write("Public Apple Music search is unavailable. Text presence will continue."); }
        }
        if (cache.Count > 200) cache.Clear();
        cache[key] = (match, DateTimeOffset.UtcNow.AddMinutes(match is null ? 2 : 60));
        return match;
    }

    public static CatalogMatch? SelectWebMatch(string html, TrackInfo track, string mode)
    {
        var script = Regex.Match(html, "<script\\b(?=[^>]*\\bid=[\"']serialized-server-data[\"'])[^>]*>(.*?)</script>",
            RegexOptions.Singleline | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        if (!script.Success) return null;
        using var document = JsonDocument.Parse(script.Groups[1].Value);
        var objects = Walk(document.RootElement).Where(e => e.ValueKind == JsonValueKind.Object).ToList();
        var albums = new Dictionary<string, string>();
        foreach (var item in objects)
        {
            if (item.TryGetProperty("contentDescriptor", out var descriptor) && Get(descriptor, "kind") == "album" &&
                descriptor.TryGetProperty("identifiers", out var ids) && !string.IsNullOrWhiteSpace(Get(item, "title")))
                albums[Get(ids, "storeAdamID")] = Get(item, "title");
        }
        var songs = new List<object>();
        foreach (var item in objects)
        {
            if (!item.TryGetProperty("contentDescriptor", out var descriptor) || Get(descriptor, "kind") != "song" ||
                !item.TryGetProperty("subtitleLinks", out var artists) || artists.ValueKind != JsonValueKind.Array ||
                !item.TryGetProperty("artwork", out var artwork) || !artwork.TryGetProperty("dictionary", out var image)) continue;
            var artist = string.Join(", ", artists.EnumerateArray().Select(e => Get(e, "title")));
            var url = Get(descriptor, "url");
            var albumId = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Segments.Last().Trim('/') : "";
            var art = Get(image, "url").Replace("{w}", "512").Replace("{h}", "512").Replace("{f}", "jpg").Replace("{c}", "bb");
            songs.Add(new { trackName = Get(item, "title"), artistName = artist,
                collectionName = albums.GetValueOrDefault(albumId, ""), artworkUrl100 = art, trackViewUrl = url });
        }
        return SelectMatch(JsonSerializer.SerializeToElement(new { results = songs }), track, mode);
    }

    public static CatalogMatch EnrichFromReleasePage(CatalogMatch match, string html)
    {
        var script = Regex.Match(html, "<script\\b(?=[^>]*\\btype=[\"']application/ld\\+json[\"'])[^>]*>(.*?)</script>",
            RegexOptions.Singleline | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        if (!script.Success) return match;
        using var json = JsonDocument.Parse(script.Groups[1].Value);
        var data = json.RootElement;
        if (data.ValueKind != JsonValueKind.Object || Get(data, "@type") is not ("MusicAlbum" or "MusicComposition" or "MusicRecording")) return match;
        var date = DateTimeOffset.TryParse(Get(data, "datePublished"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed : match.ReleaseDate;
        var genre = data.TryGetProperty("genre", out var genres)
            ? genres.ValueKind == JsonValueKind.Array ? genres.EnumerateArray().FirstOrDefault().ToString() : genres.ToString() : match.Genre;
        return match with { ReleaseDate = date, Genre = genre, ReleaseName = Get(data, "@type") == "MusicAlbum" ? Get(data, "name") : match.ReleaseName };
    }

    private static IEnumerable<JsonElement> Walk(JsonElement value)
    {
        yield return value;
        if (value.ValueKind == JsonValueKind.Object)
            foreach (var property in value.EnumerateObject())
                foreach (var child in Walk(property.Value)) yield return child;
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray())
                foreach (var child in Walk(item)) yield return child;
    }

    public static CatalogMatch? SelectMatch(JsonElement root, TrackInfo track, string artworkMode)
    {
        if (!root.TryGetProperty("results", out var entries) || entries.ValueKind != JsonValueKind.Array) return null;
        // Search song entities only. A single's own artwork takes priority in Track mode;
        // CurrentRelease mode prefers the exact album supplied by the playback session.
        var results = entries.EnumerateArray()
                .Where(item => Normalize(Get(item, "trackName")) == Normalize(track.Title) &&
                    Normalize(Get(item, "artistName")) == Normalize(track.Artist))
                .OrderByDescending(item => Score(item, track, artworkMode));
            foreach (var item in results)
            {
                var art = Get(item, "artworkUrl100").Replace("100x100bb", "512x512bb");
                var link = Get(item, "trackViewUrl");
                if (Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host == "music.apple.com" &&
                    Uri.TryCreate(art, UriKind.Absolute, out var artUri) && artUri.Scheme == "https" && artUri.Host.EndsWith(".mzstatic.com", StringComparison.OrdinalIgnoreCase))
                {
                    var date = DateTimeOffset.TryParse(Get(item, "releaseDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var releaseDate)
                        ? releaseDate : (DateTimeOffset?)null;
                    return new(art, link, date, Get(item, "primaryGenreName"),
                        item.TryGetProperty("trackNumber", out var number) && number.TryGetInt32(out var n) ? n : null, Get(item, "collectionName"));
                }
            }
        return null;
    }

    private static int Score(JsonElement item, TrackInfo track, string mode)
    {
        var album = Get(item, "collectionName");
        var isSingle = album.EndsWith(" - Single", StringComparison.OrdinalIgnoreCase);
        var exactAlbum = !string.IsNullOrWhiteSpace(track.Album) && Normalize(album) == Normalize(track.Album);
        var score = (exactAlbum ? 200 : 0) + (mode == "Track" && isSingle ? 500 : 0);
        if (item.TryGetProperty("trackTimeMillis", out var time) && time.TryGetDouble(out var milliseconds) &&
            track.Duration > TimeSpan.Zero && Math.Abs(milliseconds / 1000 - track.Duration.TotalSeconds) < 3) score += 50;
        return score;
    }

    private static string Get(JsonElement item, string key) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static string Normalize(string value) => Regex.Replace(value.Normalize(NormalizationForm.FormKC).ToLower(CultureInfo.InvariantCulture), @"[^\p{L}\p{N}]", "");
    public void Dispose() => http.Dispose();
}
