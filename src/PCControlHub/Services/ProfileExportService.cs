using System.IO;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class ExportedConfigBundle
{
    public string AppVersion { get; set; } = AppInfo.Version;
    public DateTimeOffset ExportedAt { get; set; } = DateTimeOffset.Now;
    public AppSettingsData Settings { get; set; } = new();
    public List<GameProfile> GameProfiles { get; set; } = new();
    public List<InstalledAppRecord> InstalledApps { get; set; } = new();
    public List<string> IgnoredUpdateAppIds { get; set; } = new();
}

public sealed class ProfileExportService
{
    public static byte[] EncodeBundle(
        AppSettingsData settings,
        IEnumerable<GameProfile> profiles,
        IEnumerable<InstalledAppRecord>? installedApps = null,
        IEnumerable<string>? ignoredUpdateAppIds = null)
    {
        var bundle = new ExportedConfigBundle
        {
            AppVersion = AppInfo.Version,
            ExportedAt = DateTimeOffset.Now,
            Settings = settings,
            GameProfiles = profiles.ToList(),
            InstalledApps = installedApps?.ToList() ?? new List<InstalledAppRecord>(),
            IgnoredUpdateAppIds = ignoredUpdateAppIds?.Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? new List<string>()
        };
        return PchFileCodec.Encode(bundle);
    }

    public static ExportedConfigBundle? DecodeBundle(byte[] data)
    {
        if (data == null || data.Length == 0) return null;
        return PchFileCodec.Decode<ExportedConfigBundle>(data);
    }

    public static void ExportToFile(
        string filePath,
        AppSettingsData settings,
        IEnumerable<GameProfile> profiles,
        IEnumerable<InstalledAppRecord>? installedApps = null,
        IEnumerable<string>? ignoredUpdateAppIds = null)
    {
        byte[] bytes = EncodeBundle(settings, profiles, installedApps, ignoredUpdateAppIds);
        File.WriteAllBytes(filePath, bytes);
    }

    public static ExportedConfigBundle? ImportFromFile(string filePath)
    {
        if (!File.Exists(filePath)) return null;
        byte[] bytes = File.ReadAllBytes(filePath);
        return DecodeBundle(bytes);
    }
}
