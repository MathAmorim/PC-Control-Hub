using System.IO;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class ExportedConfigBundle
{
    public int SchemaVersion { get; set; } = AppDataVault.CurrentSchemaVersion;
    public string AppVersion { get; set; } = AppInfo.Version;
    public DateTimeOffset ExportedAt { get; set; } = DateTimeOffset.Now;
    public AppSettingsData Settings { get; set; } = new();
    public List<GameProfile> GameProfiles { get; set; } = new();
    public List<InstalledAppRecord> InstalledApps { get; set; } = new();
    public List<string> IgnoredUpdateAppIds { get; set; } = new();
}

public sealed record BundleInspectionResult(
    bool IsValid,
    string? ErrorMessage,
    ExportedConfigBundle? Bundle = null,
    string? ConfirmationSummary = null);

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
            SchemaVersion = AppDataVault.CurrentSchemaVersion,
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
        var inspection = InspectBytes(data);
        return inspection.IsValid ? inspection.Bundle : null;
    }

    public static BundleInspectionResult InspectBytes(byte[]? data)
    {
        if (!PchFileCodec.TryDecode<ExportedConfigBundle>(data, out var bundle, out string? decodeError) || bundle == null)
            return new BundleInspectionResult(false, decodeError ?? "Arquivo .pch inválido.");

        // Backups gerados na v1.2.0/v1.2.1 antes do campo SchemaVersion são tratados como esquema v1
        int effectiveSchema = bundle.SchemaVersion == 0 ? 1 : bundle.SchemaVersion;
        if (effectiveSchema < AppDataVault.MinSupportedSchemaVersion)
            return new BundleInspectionResult(false, $"Versão de esquema de backup inválida ({bundle.SchemaVersion}).");

        if (effectiveSchema > AppDataVault.CurrentSchemaVersion)
        {
            return new BundleInspectionResult(
                false,
                $"Este backup usa o esquema v{effectiveSchema}, não suportado por esta versão do aplicativo (suportado até v{AppDataVault.CurrentSchemaVersion}). Atualize o PC Control Hub para importá-lo.");
        }

        if (bundle.Settings == null)
            return new BundleInspectionResult(false, "Backup inválido: bloco de configurações ausente.");

        // Valida e migra usando o mesmo pipeline do cofre principal
        var probeVault = new AppDataVault
        {
            SchemaVersion = effectiveSchema,
            Settings = bundle.Settings,
            GameProfiles = bundle.GameProfiles ?? new List<GameProfile>(),
            InstalledApps = bundle.InstalledApps ?? new List<InstalledAppRecord>(),
            IgnoredUpdateAppIds = bundle.IgnoredUpdateAppIds ?? new List<string>()
        };

        var migrated = VaultSchemaMigrator.ValidateAndMigrate(probeVault);
        if (!migrated.Success || migrated.Vault == null)
            return new BundleInspectionResult(false, migrated.ErrorMessage ?? "Conteúdo do backup inválido.");

        bundle.SchemaVersion = migrated.Vault.SchemaVersion;
        bundle.Settings = migrated.Vault.Settings;
        bundle.GameProfiles = migrated.Vault.GameProfiles;
        bundle.InstalledApps = migrated.Vault.InstalledApps;
        bundle.IgnoredUpdateAppIds = migrated.Vault.IgnoredUpdateAppIds;

        string appVer = string.IsNullOrWhiteSpace(bundle.AppVersion) ? "desconhecida" : $"v{bundle.AppVersion.TrimStart('v', 'V')}";
        string dateText = bundle.ExportedAt == default ? "data desconhecida" : bundle.ExportedAt.LocalDateTime.ToString("dd/MM/yyyy HH:mm");

        string summary =
            $"Backup criado pela versão {appVer} (esquema v{effectiveSchema}) em {dateText}.\n\n" +
            "O que será substituído:\n" +
            "• Preferências do aplicativo e configurações do Monitor de Desempenho\n" +
            $"• {bundle.GameProfiles.Count} perfil(is) de jogos\n" +
            (bundle.InstalledApps.Count > 0 ? $"• {bundle.InstalledApps.Count} aplicativo(s) no histórico\n" : "• Histórico de aplicativos atual será mantido\n") +
            (bundle.IgnoredUpdateAppIds.Count > 0 ? $"• {bundle.IgnoredUpdateAppIds.Count} atualização(ões) ignorada(s)" : "• Lista atual de atualizações ignoradas será mantida");

        return new BundleInspectionResult(true, null, bundle, summary);
    }

    public static BundleInspectionResult InspectFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new BundleInspectionResult(false, "Arquivo de backup não encontrado.");

        try
        {
            var info = new FileInfo(filePath);
            if (info.Length == 0)
                return new BundleInspectionResult(false, "O arquivo .pch selecionado está vazio.");
            if (info.Length > PchFileCodec.MaxEncodedFileSizeBytes)
                return new BundleInspectionResult(false, $"O arquivo .pch excede o tamanho máximo permitido ({PchFileCodec.MaxEncodedFileSizeBytes / (1024 * 1024)} MB).");

            byte[] bytes = File.ReadAllBytes(filePath);
            return InspectBytes(bytes);
        }
        catch (Exception ex)
        {
            return new BundleInspectionResult(false, $"Não foi possível ler o arquivo de backup: {ex.Message}");
        }
    }

    public static (bool Success, string? ErrorMessage) ApplyBundleTransactionally(AppDataStore store, ExportedConfigBundle bundle)
    {
        return store.ReplaceVaultTransactionally(current =>
        {
            current.Settings ??= new AppSettingsData();
            current.Settings.IncludeBetaUpdates = bundle.Settings.IncludeBetaUpdates;
            current.Settings.Overlay = (bundle.Settings.Overlay ?? new OverlaySettings()).Clone();
            current.Settings.MinimizeToTrayOnClose = bundle.Settings.MinimizeToTrayOnClose;
            current.Settings.StartMinimizedToTray = bundle.Settings.StartMinimizedToTray;
            current.GameProfiles = bundle.GameProfiles.ToList();

            if (bundle.InstalledApps.Count > 0)
                current.InstalledApps = bundle.InstalledApps.ToList();
            if (bundle.IgnoredUpdateAppIds.Count > 0)
                current.IgnoredUpdateAppIds = bundle.IgnoredUpdateAppIds.ToList();

            return current;
        });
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
        var inspection = InspectFile(filePath);
        return inspection.IsValid ? inspection.Bundle : null;
    }
}
