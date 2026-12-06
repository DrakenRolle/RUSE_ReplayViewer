
using System.Text.Json;

namespace RuseReplay.Core.Settings;

/// <summary>User settings, kept in %APPDATA%\RuseReplayViewer\settings.json.</summary>
public sealed class AppSettings
{
    public List<string> ExtraFolders { get; set; } = [];
    public bool ExportIncludeRaw { get; set; } = true;
    public string? LastExportFolder { get; set; }

    /// <summary>"de" or "en"; empty means the Windows display language.</summary>
    public string? Language { get; set; }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RuseReplayViewer", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // A broken settings file must not keep the viewer from starting.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not saving settings is not worth an error dialog.
        }
    }
}
