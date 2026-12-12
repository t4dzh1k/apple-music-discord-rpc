namespace AppleMusicRpc.Core;

public static class PresenceBuilder
{
    public static Dictionary<string, object?>? Build(TrackInfo? track, AppSettings settings,
        CatalogMatch? catalog, DateTimeOffset now)
    {
        if (track is null || (!track.IsPlaying && settings.HideWhenPaused)) return null;
        var activity = new Dictionary<string, object?>
        {
            ["type"] = NormalizeType(settings.ActivityType),
            ["status_display_type"] = Math.Clamp(settings.StatusDisplayType, 0, 2),
            ["instance"] = false
        };
        var name = PresenceText.Render(settings.NameTemplate, track, catalog, now, settings.HideSingleAlbum);
        activity["name"] = Limit(string.IsNullOrWhiteSpace(name) ? "Apple Music" : name);
        AddText(activity, "details", PresenceText.Render(settings.DetailsTemplate, track, catalog, now, settings.HideSingleAlbum));
        AddText(activity, "state", PresenceText.Render(settings.StateTemplate, track, catalog, now, settings.HideSingleAlbum));
        if (settings.ShowTime && track.IsPlaying && track.Duration > TimeSpan.Zero)
        {
            var start = now - track.CurrentPosition(now);
            activity["timestamps"] = new { start = start.ToUnixTimeSeconds(), end = (start + track.Duration).ToUnixTimeSeconds() };
        }
        var assets = new Dictionary<string, object?>();
        if (settings.ShowArtwork && catalog is not null)
        {
            assets["large_image"] = catalog.ArtworkUrl;
            assets["large_url"] = catalog.TrackUrl;
            AddText(assets, "large_text", PresenceText.Render(settings.LargeTextTemplate, track, catalog, now, settings.HideSingleAlbum));
        }
        if (PresenceText.IsWebUrl(settings.SmallImageUrl))
        {
            assets["small_image"] = settings.SmallImageUrl;
            AddText(assets, "small_text", PresenceText.Render(settings.SmallTextTemplate, track, catalog, now, settings.HideSingleAlbum));
        }
        if (assets.Count > 0) activity["assets"] = assets;
        var buttons = new List<object>();
        if (settings.ShowButton)
        {
            AddButton(buttons, PresenceText.Render(settings.ButtonTemplate, track, catalog, now, settings.HideSingleAlbum),
                string.IsNullOrWhiteSpace(settings.ButtonUrl) ? DefaultTrackUrl(track, settings, catalog) : settings.ButtonUrl);
            AddButton(buttons, PresenceText.Render(settings.SecondButtonTemplate, track, catalog, now, settings.HideSingleAlbum), settings.SecondButtonUrl);
        }
        if (buttons.Count > 0) activity["buttons"] = buttons;
        return activity;
    }

    public static int NormalizeType(int type) => type is 0 or 2 or 3 or 5 ? type : 2;

    public static string DefaultTrackUrl(TrackInfo track, AppSettings settings, CatalogMatch? catalog)
    {
        if (catalog is not null) return catalog.TrackUrl;
        var term = $"{track.Artist} {track.Title}".Trim();
        var prefix = $"https://music.apple.com/{Uri.EscapeDataString(settings.CatalogCountry.ToLowerInvariant())}/search?term=";
        while (prefix.Length + Uri.EscapeDataString(term).Length > 512 && term.Length > 0)
            term = Limit(term, term.Length - 1, 0);
        return prefix + Uri.EscapeDataString(term);
    }

    private static void AddText(Dictionary<string, object?> target, string key, string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) target[key] = Limit(value);
    }

    private static void AddButton(List<object> target, string text, string? url)
    {
        if (!string.IsNullOrWhiteSpace(text) && PresenceText.IsWebUrl(url) && url!.Length <= 512)
            target.Add(new { label = Limit(text, 32, 1), url });
    }

    // Discord limits these fields to 128 characters; don't split a UTF-16 surrogate pair.
    public static string Limit(string text, int maximum = 128, int minimum = 2)
    {
        if (text.Length <= maximum) return text.Length < minimum ? text.PadRight(minimum) : text;
        var count = char.IsHighSurrogate(text[maximum - 1]) ? maximum - 1 : maximum;
        return text[..count];
    }
}
