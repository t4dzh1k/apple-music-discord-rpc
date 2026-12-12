using System.IO;
using System.Text.Json;
using AppleMusicRpc.Core;

namespace AppleMusicRpc.Services;

public static class SettingsStore
{
    public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppleMusicRPC");
    public static string FilePath => Path.Combine(DirectoryPath, "settings.json");
    public static AppSettings Load()
    {
        try
        {
            var settings = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new()
                : new AppSettings();
            // Migrate the former built-in label without changing user-authored templates.
            if (settings.ButtonTemplate == "\u041e\u0442\u043a\u0440\u044b\u0442\u044c \u0432 Apple Music")
                settings.ButtonTemplate = "Open in Apple Music";
            return settings;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            AppLog.Write("Could not read settings: " + ex.Message);
            return new();
        }
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(DirectoryPath);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, FilePath, overwrite: true);
    }
}

public static class AppLog
{
    private static readonly object Gate = new();
    public static event Action<string>? Message;
    public static void Write(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss}  {message}";
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(SettingsStore.DirectoryPath);
                var path = Path.Combine(SettingsStore.DirectoryPath, "app.log");
                if (File.Exists(path) && new FileInfo(path).Length > 512_000)
                    File.Move(path, path + ".old", true);
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Message?.Invoke(line);
    }
}
