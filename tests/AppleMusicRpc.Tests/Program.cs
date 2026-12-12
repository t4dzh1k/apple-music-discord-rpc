using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using AppleMusicRpc.Core;
using AppleMusicRpc.Services;

var passed = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name);
    passed++;
}
JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
var track = new TrackInfo("Song", "Artist", "Album", true, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(180), now);
var settings = new AppSettings();
var catalog = new CatalogMatch("https://is1-ssl.mzstatic.com/image.jpg", "https://music.apple.com/us/album/test/123?i=456");
var presence = Json(PresenceBuilder.Build(track, settings, catalog, now.AddSeconds(5))!);
Check(presence.GetProperty("type").GetInt32() == 2 && presence.GetProperty("state").GetString() == "Artist", "Listening activity shows only artist below track title");
Check(presence.GetProperty("timestamps").GetProperty("start").GetInt64() == now.ToUnixTimeSeconds() - 30, "Elapsed position advances without resetting timestamps");
Check(presence.GetProperty("timestamps").GetProperty("end").GetInt64() == now.ToUnixTimeSeconds() + 150, "Countdown matches track duration");
Check(presence.GetProperty("assets").GetProperty("large_image").GetString() == catalog.ArtworkUrl, "Public artwork URL");
Check(presence.GetProperty("buttons")[0].GetProperty("url").GetString() == catalog.TrackUrl, "Apple Music button URL");
Check(PresenceBuilder.Build(track with { IsPlaying = false }, settings, catalog, now) is null, "Pause clears status by default");
Check(PresenceBuilder.Build(null, settings, null, now) is null, "Missing media session clears status");
presence = Json(PresenceBuilder.Build(track with { IsPlaying = false }, settings with { HideWhenPaused = false, StateTemplate = "{artist} · {status}" }, catalog, now)!);
Check(!presence.TryGetProperty("timestamps", out _) && presence.GetProperty("state").GetString()!.Contains("Paused"), "Visible pause has no running timer");
presence = Json(PresenceBuilder.Build(track, settings with { ShowArtwork = false, ShowButton = false, ShowTime = false }, catalog, now)!);
Check(!presence.TryGetProperty("assets", out _) && !presence.TryGetProperty("buttons", out _) && !presence.TryGetProperty("timestamps", out _) && presence.GetProperty("state").GetString() == "Artist", "Privacy and display settings respected");
Check(!Json(PresenceBuilder.Build(track, settings, null, now)!).TryGetProperty("assets", out _), "Unavailable catalog does not block text presence");
Check(track.CurrentPosition(now.AddHours(1)) == track.Duration, "Progress clamps at duration");
Check((track with { Position = TimeSpan.FromSeconds(-3) }).CurrentPosition(now) == TimeSpan.Zero, "Negative positions clamp at zero");
var longTitle = new string('a', 127) + "🎧";
Check(PresenceBuilder.Limit(longTitle).Length == 127 && !char.IsHighSurrogate(PresenceBuilder.Limit(longTitle)[^1]), "Unicode truncation preserves surrogate pairs");
Check(settings.ApplicationId == "1544367526690029629", "Shared Discord application is configured for new users");
var legacySettings = JsonSerializer.Deserialize<AppSettings>("{\"ApplicationId\":\"123456789012345678\",\"ShowArtwork\":false,\"AutoConnect\":false}")!;
Check(legacySettings.ApplicationId == settings.ApplicationId && !legacySettings.ShowArtwork && !legacySettings.AutoConnect,
    "Legacy installations use shared ID while retaining display and connection preferences");
Check(!JsonSerializer.SerializeToElement(settings).TryGetProperty("ApplicationId", out _), "User settings cannot override shared application identity");
Check(settings.HideSingleAlbum && legacySettings.HideSingleAlbum, "Single album hiding defaults on for new and existing settings");
foreach (var albumName in new[] { "Song - Single", "Song -- Single", "Song – Single", "Song — SINGLE" })
{
    var singleTrack = track with { Album = albumName };
    Check(PresenceText.Render("{album}", singleTrack, null, now) == "", $"Single album is blank: {albumName}");
}
var singleRelease = catalog with { ReleaseName = "Song - Single" };
Check(PresenceText.Render("{album}", track with { Album = "Song" }, singleRelease, now) == "",
    "Catalog single is hidden when Apple Music omits the suffix");
Check(PresenceText.Render("{album}", track with { Album = "Real Album" }, singleRelease, now) == "Real Album",
    "Single artwork lookup never hides the current full album");
Check(PresenceText.Render("{album}", track with { Album = "Single" }, null, now) == "Single",
    "An album literally named Single is preserved");
Check(PresenceText.Render("{album}", track with { Album = "" }, null, now) == "—",
    "Unknown album is not misclassified as a single");
var singleFields = settings with { NameTemplate = "{album}", DetailsTemplate = "{album}", StateTemplate = "{album}",
    LargeTextTemplate = "{album}", SmallTextTemplate = "{album}", SmallImageUrl = "https://example.com/icon.png",
    ButtonTemplate = "{album}", SecondButtonTemplate = "{album}", SecondButtonUrl = "https://example.com" };
var singleSong = track with { Album = "Song - Single" };
var hiddenSingle = Json(PresenceBuilder.Build(singleSong, singleFields, singleRelease, now)!);
Check(!hiddenSingle.TryGetProperty("details", out _) && !hiddenSingle.TryGetProperty("state", out _) &&
    !hiddenSingle.TryGetProperty("buttons", out _) && !hiddenSingle.GetProperty("assets").TryGetProperty("large_text", out _) &&
    !hiddenSingle.GetProperty("assets").TryGetProperty("small_text", out _), "Hidden single albums are omitted from every configurable text field");
var visibleSingle = Json(PresenceBuilder.Build(singleSong, singleFields with { HideSingleAlbum = false }, singleRelease, now)!);
Check(visibleSingle.GetProperty("details").GetString() == "Song - Single" && visibleSingle.GetProperty("state").GetString() == "Song - Single" &&
    visibleSingle.GetProperty("assets").GetProperty("large_text").GetString() == "Song - Single" &&
    visibleSingle.GetProperty("buttons").GetArrayLength() == 2, "Disabling single hiding restores original album text everywhere");
Check(!JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings with { HideSingleAlbum = false }))!.HideSingleAlbum,
    "Single album preference survives saving and loading");
Check(MediaService.IsAppleMusic("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App") && !MediaService.IsAppleMusic("Spotify.exe") && !MediaService.IsAppleMusic("chrome.exe"), "Only Apple Music sessions are selected");
Check(MediaService.ParseMetadata("Artist — Album", "") == ("Artist", "Album"), "Apple Music combined metadata is separated");
Check(MediaService.ParseMetadata("Artist — Name", "Existing album") == ("Artist — Name", "Existing album"), "Explicit album metadata takes precedence");

var release = catalog with { ReleaseDate = new DateTimeOffset(2024, 3, 8, 0, 0, 0, TimeSpan.Zero), Genre = "Electronic", TrackNumber = 7 };
Check(PresenceText.Render("{artist} — {title} ({release_year}) · {genre}", track, release, now) == "Artist — Song (2024) · Electronic",
    "Custom text combines track and catalog fields");
Check(PresenceText.Render("{release_date} / {track_number} / {duration} / {remaining}", track, release, now) == "08.03.2024 / 7 / 3:00 / 2:30",
    "Release date, track number and time fields are formatted");
Check(PresenceText.Render("{release_date} / {release_year} / {genre}", track, null, now) == "— / — / —",
    "Unavailable release metadata is not invented");
Check(PresenceText.Render("{title}", track with { Title = "Song {artist}" }, release, now) == "Song {artist}",
    "Tokens inside media metadata remain literal");
Check(PresenceText.UnknownToken("{titel}") == "titel" && PresenceText.UnknownToken("{TITLE}") is null,
    "Unknown template fields are detected and known fields ignore case");
Check(PresenceText.NeedsCatalog(settings with { ShowArtwork = false, ShowButton = false, DetailsTemplate = "{release_year}" }),
    "Release metadata is fetched even with artwork and buttons disabled");
Check(!PresenceText.NeedsCatalog(settings with { ShowArtwork = false, ShowButton = false }),
    "Basic track templates do not require a catalog request");
var customized = settings with { DetailsTemplate = "{artist}", StateTemplate = "{album} · {release_year}",
    LargeTextTemplate = "{title} / {release_date}", SmallTextTemplate = "{genre}",
    SmallImageUrl = "https://example.com/icon.png", ButtonTemplate = "{artist}",
    SecondButtonTemplate = "Релиз {release_year}", SecondButtonUrl = "https://example.com/release", StatusDisplayType = 1 };
presence = Json(PresenceBuilder.Build(track, customized, release, now)!);
Check(presence.GetProperty("details").GetString() == "Artist" && presence.GetProperty("state").GetString() == "Album · 2024",
    "Both visible lines honor independent user templates");
Check(presence.GetProperty("assets").GetProperty("large_text").GetString() == "Song / 08.03.2024" &&
    presence.GetProperty("assets").GetProperty("small_text").GetString() == "Electronic",
    "Both image hover texts honor independent user templates");
Check(presence.GetProperty("buttons").GetArrayLength() == 2 && presence.GetProperty("buttons")[1].GetProperty("label").GetString() == "Релиз 2024" &&
    presence.GetProperty("status_display_type").GetInt32() == 1, "Two buttons and member list status honor user settings");
presence = Json(PresenceBuilder.Build(track, settings with { DetailsTemplate = "", StateTemplate = "", LargeTextTemplate = "", ButtonTemplate = "" }, release, now)!);
Check(!presence.TryGetProperty("details", out _) && !presence.TryGetProperty("state", out _) &&
    !presence.GetProperty("assets").TryGetProperty("large_text", out _) && !presence.TryGetProperty("buttons", out _),
    "Hidden text fields are omitted from Discord payload");
presence = Json(PresenceBuilder.Build(track, settings with { ButtonTemplate = new string('x', 40), ButtonUrl = "https://example.com" }, null, now)!);
Check(presence.GetProperty("buttons")[0].GetProperty("label").GetString()!.Length == 32,
    "Custom button works without catalog and respects Discord label limit");
Check(!PresenceText.IsWebUrl("javascript:alert(1)") && !PresenceText.IsWebUrl("file:///C:/secret") && PresenceText.IsWebUrl("https://example.com"),
    "Only web URLs are accepted for images and buttons");
var roundTrip = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(customized))!;
Check(roundTrip.DetailsTemplate == customized.DetailsTemplate && roundTrip.SecondButtonUrl == customized.SecondButtonUrl,
    "Custom appearance survives settings save and reload");
var separate = settings with { ActivityType = 0, NameTemplate = "{title}", DetailsTemplate = "{artist}",
    StateTemplate = "{album}", LargeTextTemplate = "Релиз {release_year}" };
presence = Json(PresenceBuilder.Build(track, separate, release, now)!);
Check(presence.GetProperty("name").GetString() == "Song" && presence.GetProperty("details").GetString() == "Artist" &&
    presence.GetProperty("state").GetString() == "Album",
    "Playing has three separate visible lines in Discord order");
var changedHover = Json(PresenceBuilder.Build(track, separate with { LargeTextTemplate = "Другая подсказка" }, release, now)!);
Check(changedHover.GetProperty("state").GetString() == presence.GetProperty("state").GetString() &&
    changedHover.GetProperty("assets").GetProperty("large_text").GetString() == "Другая подсказка",
    "Changing artwork tooltip does not change Playing third line");
var changedThird = Json(PresenceBuilder.Build(track, separate with { StateTemplate = "{release_date}" }, release, now)!);
Check(changedThird.GetProperty("state").GetString() == "08.03.2024" &&
    changedThird.GetProperty("assets").GetProperty("large_text").GetString() == "Релиз 2024",
    "Changing Playing third line does not change artwork tooltip");
foreach (var type in new[] { 0, 2, 3, 5 })
{
    var typed = Json(PresenceBuilder.Build(track, settings with { ActivityType = type, NameTemplate = "Мой плейлист · {artist}" }, release, now)!);
    Check(typed.GetProperty("type").GetInt32() == type && typed.GetProperty("name").GetString() == "Мой плейлист · Artist",
        $"Activity type {type} supports a custom name with metadata");
    if (type != 0)
        Check(typed.GetProperty("assets").GetProperty("large_text").GetString() == "Song" && !PresenceLayout.HasIndependentTooltip(type),
            $"Type {type} retains Discord's shared third line and tooltip");
}
Check(PresenceBuilder.NormalizeType(1) == 2 && PresenceBuilder.NormalizeType(999) == 2,
    "Unsupported activity types fall back to Listening");
presence = Json(PresenceBuilder.Build(track, settings, null, now)!);
Check(presence.GetProperty("buttons")[0].GetProperty("url").GetString()!.StartsWith("https://music.apple.com/us/search?term="),
    "Listen button remains available when a track is missing from the catalog");
var longSearch = PresenceBuilder.DefaultTrackUrl(track with { Artist = new string('я', 180), Title = new string('ю', 180) + "🎧" }, settings, null);
Check(longSearch.Length <= 512 && PresenceText.IsWebUrl(longSearch), "Unicode search fallback fits Discord button URL limit");
using (var search = JsonDocument.Parse("""
    {"results":[
      {"trackName":"Song","artistName":"Artist","collectionName":"Album","releaseDate":"2023-01-01T00:00:00Z","primaryGenreName":"Pop","trackNumber":4,"artworkUrl100":"https://is1-ssl.mzstatic.com/album/100x100bb.jpg","trackViewUrl":"https://music.apple.com/us/album/test/1?i=2"},
      {"trackName":"Song","artistName":"Artist","collectionName":"Song - Single","releaseDate":"2022-05-06T00:00:00Z","trackNumber":1,"artworkUrl100":"https://is1-ssl.mzstatic.com/single/100x100bb.jpg","trackViewUrl":"https://music.apple.com/us/album/test/3?i=4"},
      {"trackName":"Song","artistName":"Different artist","collectionName":"Song - Single","artworkUrl100":"https://is1-ssl.mzstatic.com/wrong/100x100bb.jpg","trackViewUrl":"https://music.apple.com/us/album/test/5?i=6"}
    ]}
    """))
{
    var single = CatalogService.SelectMatch(search.RootElement, track, "Track");
    var album = CatalogService.SelectMatch(search.RootElement, track, "CurrentRelease");
    Check(single?.ArtworkUrl.Contains("/single/512x512bb") == true && single.ReleaseDate?.Year == 2022,
        "Track mode selects the matching single's artwork and release metadata");
    Check(album?.ArtworkUrl.Contains("/album/") == true && album.TrackNumber == 4,
        "Current release mode selects the actual playing album");
    Check(CatalogService.SelectMatch(search.RootElement, track with { Title = "Unknown song" }, "Track") is null,
        "A different song's artwork is never substituted");
}

const string publicSearch = """
    <script id="serialized-server-data" type="application/json">
    {"data":[{"items":[
      {"title":"Song - Single","contentDescriptor":{"kind":"album","identifiers":{"storeAdamID":"11"}}},
      {"title":"Song","subtitleLinks":[{"title":"Artist"}],"artwork":{"dictionary":{"url":"https://is1-ssl.mzstatic.com/single/{w}x{h}bb.{f}"}},"contentDescriptor":{"kind":"song","url":"https://music.apple.com/us/album/song/11?i=12"}},
      {"title":"Song","subtitleLinks":[{"title":"Wrong Artist"}],"artwork":{"dictionary":{"url":"https://is1-ssl.mzstatic.com/wrong/{w}x{h}bb.{f}"}},"contentDescriptor":{"kind":"song","url":"https://music.apple.com/us/album/wrong/13?i=14"}}
    ]}]}
    </script>
    """;
var webSong = CatalogService.SelectWebMatch(publicSearch, track, "Track");
Check(webSong?.ArtworkUrl == "https://is1-ssl.mzstatic.com/single/512x512bb.jpg" && webSong.ReleaseName == "Song - Single",
    "Public Apple Music search resolves streaming-only track artwork");
Check(CatalogService.SelectWebMatch(publicSearch, track with { Artist = "Unknown" }, "Track") is null &&
    CatalogService.SelectWebMatch("<html>Page format changed</html>", track, "Track") is null,
    "Public search rejects mismatched artists and tolerates missing page data");
var enriched = CatalogService.EnrichFromReleasePage(webSong!, """
    <script type="application/ld+json">{"@type":"MusicAlbum","name":"Song - Single","datePublished":"2024-03-08","genre":["Electronic","Music"]}</script>
    """);
Check(enriched.ReleaseDate?.Year == 2024 && enriched.Genre == "Electronic",
    "Release page supplies metadata missing from iTunes search");
if (args.Contains("--live-catalog"))
{
    using var liveTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
    using var live = new CatalogService();
    var actual = await live.FindAsync(new TrackInfo("NEW RAG", "CLONNEX", "NEW RAG - Single", true,
        TimeSpan.Zero, TimeSpan.FromSeconds(90), now), liveTimeout.Token);
    Check(actual is not null && actual.ReleaseDate is not null, "Live Apple Music fallback finds CLONNEX release and artwork");
    using var imageClient = new HttpClient();
    var image = await imageClient.GetByteArrayAsync(actual!.ArtworkUrl, liveTimeout.Token);
    Check(image is { Length: > 1000 }, "Selected track artwork is publicly downloadable for Discord");
}

// Test a real asynchronous Windows named pipe, including fragmented frames and PING/PONG.
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var token = timeout.Token;
var name = "applemusicrpc-test-" + Guid.NewGuid().ToString("N");
using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
var peer = Task.Run(async () =>
{
    await server.WaitForConnectionAsync(token);
    var handshake = await DiscordRpcClient.ReadFrameAsync(server, token);
    Check(handshake.Opcode == 0 && JsonDocument.Parse(handshake.Body).RootElement.GetProperty("client_id").GetString() == "1544367526690029629", "IPC handshake uses shared application ID");
    // Deliberately split the header and JSON across writes.
    var body = Encoding.UTF8.GetBytes("{\"evt\":\"READY\",\"data\":{\"user\":{\"username\":\"test-user\"}}}");
    var header = new byte[8];
    BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0, 4), 1);
    BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4, 4), body.Length);
    await server.WriteAsync(header.AsMemory(0, 3), token);
    await Task.Delay(20, token);
    await server.WriteAsync(header.AsMemory(3), token);
    await server.WriteAsync(body.AsMemory(0, 9), token);
    await Task.Delay(20, token);
    await server.WriteAsync(body.AsMemory(9), token);
    await DiscordRpcClient.WriteFrameAsync(server, 3, Encoding.UTF8.GetBytes("ping"), token);
    var sawPong = false;
    for (var received = 0; received < 2;)
    {
        var frame = await DiscordRpcClient.ReadFrameAsync(server, token);
        if (frame.Opcode == 4) { sawPong = Encoding.UTF8.GetString(frame.Body) == "ping"; continue; }
        using var request = JsonDocument.Parse(frame.Body);
        var root = request.RootElement;
        Check(root.GetProperty("cmd").GetString() == "SET_ACTIVITY", "IPC sends SET_ACTIVITY");
        if (received == 0)
            Check(root.GetProperty("args").GetProperty("activity").GetProperty("details").GetString() == "Song" &&
                root.GetProperty("args").GetProperty("activity").GetProperty("state").GetString() == "Artist", "IPC carries track title and artist without album");
        else
            Check(root.GetProperty("args").GetProperty("activity").ValueKind == JsonValueKind.Null, "IPC explicitly clears activity");
        var response = JsonSerializer.SerializeToUtf8Bytes(new { cmd = "SET_ACTIVITY", nonce = root.GetProperty("nonce").GetString(), data = root.GetProperty("args").GetProperty("activity").Clone() });
        await DiscordRpcClient.WriteFrameAsync(server, 1, response, token);
        received++;
    }
    // PONG can arrive before or after a request because writes are serialized.
    if (!sawPong)
    {
        var pong = await DiscordRpcClient.ReadFrameAsync(server, token);
        sawPong = pong.Opcode == 4 && Encoding.UTF8.GetString(pong.Body) == "ping";
    }
    Check(sawPong, "IPC responds to heartbeat");
});
await using (var client = new DiscordRpcClient())
{
    await client.ConnectAsync(settings.ApplicationId, token, name);
    Check(client.IsConnected && client.Username == "test-user", "READY establishes authenticated local connection");
    await client.SetActivityAsync(PresenceBuilder.Build(track, settings, catalog, now), token);
    Check(client.ConfirmedButtonCount == 1 && client.LastAcknowledgedActivity?.GetProperty("name").GetString() == "Apple Music",
        "RPC records acknowledged name and button count for diagnostics");
    await client.SetActivityAsync(null, token);
    Check(client.ConfirmedButtonCount == 0, "Clearing presence resets confirmed button diagnostics");
    await peer;
    await client.DisconnectAsync();
    Check(!client.IsConnected, "Disconnect releases pipe");
}

// A Discord error must reach the caller instead of reporting a false successful publish.
var errorName = "applemusicrpc-test-" + Guid.NewGuid().ToString("N");
using var errorServer = new NamedPipeServerStream(errorName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
var errorPeer = Task.Run(async () =>
{
    await errorServer.WaitForConnectionAsync(token);
    await DiscordRpcClient.ReadFrameAsync(errorServer, token);
    await DiscordRpcClient.WriteFrameAsync(errorServer, 1, Encoding.UTF8.GetBytes("{\"evt\":\"READY\",\"data\":{}}"), token);
    var request = await DiscordRpcClient.ReadFrameAsync(errorServer, token);
    using var json = JsonDocument.Parse(request.Body);
    await DiscordRpcClient.WriteFrameAsync(errorServer, 1, JsonSerializer.SerializeToUtf8Bytes(new
    {
        evt = "ERROR", nonce = json.RootElement.GetProperty("nonce").GetString(), data = new { code = 4000, message = "Invalid activity" }
    }), token);
});
await using (var client = new DiscordRpcClient())
{
    await client.ConnectAsync(settings.ApplicationId, token, errorName);
    var rejected = false;
    try { await client.SetActivityAsync(null, token); }
    catch (IOException ex) { rejected = ex.Message.Contains("Invalid activity"); }
    Check(rejected, "Discord errors are surfaced to the UI");
    await errorPeer;
}

using (var oversized = new MemoryStream(new byte[] { 1, 0, 0, 0, 255, 255, 255, 127 }))
{
    var rejected = false;
    try { await DiscordRpcClient.ReadFrameAsync(oversized, token); }
    catch (IOException) { rejected = true; }
    Check(rejected, "Malformed frame length is rejected before allocation");
}
Console.WriteLine($"\n{passed} checks passed.");
