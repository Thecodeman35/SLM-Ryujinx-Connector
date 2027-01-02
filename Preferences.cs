using System.Text.Json;

namespace SLMDesktopConnector;

record Preferences(string? Server, string? Folder, string? Emulator, bool Dark = false, bool AutoScroll = true, string Languages = "", string DownloadMode = "All files", bool RememberApi = true, bool RememberConsole = true, string? Switch2Folder = null, string? Switch2Emulator = null, bool ShowSwitch2 = true, bool ShowSwitch1 = true)
{
    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SLMDesktopConnector", "settings.json");

    public static Preferences? Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath)) : null; }
        catch (IOException) { return null; }
        catch (JsonException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static void Save(Preferences settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
    }
}
