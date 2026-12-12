using System.Text.Json.Serialization;

namespace AppleMusicRpc.Core;

public sealed record AppSettings
{
    public const string SharedApplicationId = "1544367526690029629";
    // The application identity belongs to this build, not to an individual user's settings.
    // Ignore legacy JSON IDs as well so existing installations use the same application.
    [JsonIgnore]
    public string ApplicationId => SharedApplicationId;
    public bool ShowArtwork { get; set; } = true;
    public bool ShowTime { get; set; } = true;
    public bool ShowButton { get; set; } = true;
    public bool HideWhenPaused { get; set; } = true;
    public bool HideSingleAlbum { get; set; } = true;
    public bool AutoConnect { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool RunAtStartup { get; set; }
    public int ActivityType { get; set; } = 2;
    public string NameTemplate { get; set; } = "Apple Music";
    public string DetailsTemplate { get; set; } = "{title}";
    public string StateTemplate { get; set; } = "{artist}";
    public string LargeTextTemplate { get; set; } = "{title}";
    public string SmallTextTemplate { get; set; } = "{status}";
    public string ButtonTemplate { get; set; } = "Open in Apple Music";
    public string SecondButtonTemplate { get; set; } = "";
    public string ButtonUrl { get; set; } = "";
    public string SecondButtonUrl { get; set; } = "";
    public string SmallImageUrl { get; set; } = "";
    public string ArtworkMode { get; set; } = "Track";
    public string CatalogCountry { get; set; } = "US";
    public int StatusDisplayType { get; set; }
}

public sealed record TrackInfo(string Title, string Artist, string Album, bool IsPlaying,
    TimeSpan Position, TimeSpan Duration, DateTimeOffset CapturedAt)
{
    public string Key => $"{Title}\u001f{Artist}\u001f{Album}";
    public TimeSpan CurrentPosition(DateTimeOffset now)
    {
        var position = Position + (IsPlaying ? now - CapturedAt : TimeSpan.Zero);
        return TimeSpan.FromSeconds(Math.Clamp(position.TotalSeconds, 0,
            Duration > TimeSpan.Zero ? Duration.TotalSeconds : double.MaxValue));
    }
}

public sealed record CatalogMatch(string ArtworkUrl, string TrackUrl, DateTimeOffset? ReleaseDate = null,
    string Genre = "", int? TrackNumber = null, string ReleaseName = "");
