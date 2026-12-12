namespace AppleMusicRpc.Core;

public static class PresenceLayout
{
    public static bool HasIndependentTooltip(int type) => PresenceBuilder.NormalizeType(type) == 0;
    public static string TypeName(int type) => PresenceBuilder.NormalizeType(type) switch
    {
        0 => "Playing", 3 => "Watching", 5 => "Competing in", _ => "Listening to"
    };
}
