using System.IO;
using System.Text.Json;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class ExportedConfigBundle
{
    public string AppVersion { get; set; } = AppInfo.Version;
    public DateTimeOffset ExportedAt { get; set; } = DateTimeOffset.Now;
    public AppSettingsData Settings { get; set; } = new();
    public List<GameProfile> GameProfiles { get; set; } = new();
}

public sealed class ProfileExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string SerializeBundle(AppSettingsData settings, IEnumerable<GameProfile> profiles)
    {
        var bundle = new ExportedConfigBundle
        {
            AppVersion = AppInfo.Version,
            ExportedAt = DateTimeOffset.Now,
            Settings = settings,
            GameProfiles = profiles.ToList()
        };
        return JsonSerializer.Serialize(bundle, JsonOptions);
    }

    public static ExportedConfigBundle? DeserializeBundle(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<ExportedConfigBundle>(json);
        }
        catch
        {
            return null;
        }
    }

    public static void ExportToFile(string filePath, AppSettingsData settings, IEnumerable<GameProfile> profiles)
    {
        string json = SerializeBundle(settings, profiles);
        File.WriteAllText(filePath, json);
    }

    public static ExportedConfigBundle? ImportFromFile(string filePath)
    {
        if (!File.Exists(filePath)) return null;
        string json = File.ReadAllText(filePath);
        return DeserializeBundle(json);
    }
}
