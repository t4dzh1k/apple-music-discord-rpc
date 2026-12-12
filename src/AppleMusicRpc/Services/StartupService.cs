using Microsoft.Win32;

namespace AppleMusicRpc.Services;

public static class StartupService
{
    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (enabled)
            key.SetValue("AppleMusicRPC", $"\"{Environment.ProcessPath}\" --minimized");
        else key.DeleteValue("AppleMusicRPC", throwOnMissingValue: false);
    }
}
