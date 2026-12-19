using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class WeeklyCheckupSummary
{
    public DateTimeOffset CheckedAt { get; set; } = DateTimeOffset.Now;
    public bool Succeeded { get; set; } = true;
    public string? ErrorMessage { get; set; }
    public double FreedMegabytes { get; set; }
    public int DeletedFiles { get; set; }
    public int PendingUpdatesCount { get; set; }
    public List<string> PendingUpdateNames { get; set; } = new();
    public bool IsDismissed { get; set; }
}

public sealed class AppDataVault
{
    public const int CurrentSchemaVersion = 2;
    public const int MinSupportedSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public AppSettingsData Settings { get; set; } = new();
    public List<GameProfile> GameProfiles { get; set; } = new();
    public List<InstalledAppRecord> InstalledApps { get; set; } = new();
    public List<string> IgnoredUpdateAppIds { get; set; } = new();
    public WeeklyCheckupSummary? LastWeeklyCheckup { get; set; }
    public List<AuditLogEntry> AuditLogs { get; set; } = new();
}

public sealed record VaultMigrationResult(bool Success, AppDataVault? Vault, string? ErrorMessage = null);

/// <summary>
/// Pipeline explícito de validação e migração entre versões do esquema .pch.
/// </summary>
public static class VaultSchemaMigrator
{
    public static VaultMigrationResult ValidateAndMigrate(AppDataVault? vault)
    {
        if (vault == null)
            return new VaultMigrationResult(false, null, "Estrutura interna do arquivo .pch está vazia ou malformada.");

        if (vault.SchemaVersion < AppDataVault.MinSupportedSchemaVersion)
            return new VaultMigrationResult(false, null, $"Versão de esquema inválida ({vault.SchemaVersion}).");

        if (vault.SchemaVersion > AppDataVault.CurrentSchemaVersion)
        {
            return new VaultMigrationResult(
                false,
                null,
                $"Versão de esquema não suportada (v{vault.SchemaVersion}). Atualize o PC Control Hub para abrir este arquivo (suportado até v{AppDataVault.CurrentSchemaVersion}).");
        }

        // Migração explícita v1 -> v2: normaliza coleções, deduplica ignorados/apps e garante ordem válida de seções do overlay
        if (vault.SchemaVersion == 1)
        {
            NormalizeVaultContents(vault);
            vault.SchemaVersion = 2;
        }

        NormalizeVaultContents(vault);
        return new VaultMigrationResult(true, vault);
    }

    public static void NormalizeVaultContents(AppDataVault vault)
    {
        vault.Settings ??= new AppSettingsData();
        vault.Settings.Overlay ??= new OverlaySettings();
        NormalizeOverlaySettings(vault.Settings.Overlay);

        vault.GameProfiles = (vault.GameProfiles ?? new List<GameProfile>())
            .Where(p => p != null && !string.IsNullOrWhiteSpace(p.Name))
            .ToList();

        vault.InstalledApps = (vault.InstalledApps ?? new List<InstalledAppRecord>())
            .Where(a => a != null && !string.IsNullOrWhiteSpace(a.Id))
            .GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => x.LastUpdatedAt ?? x.InstalledAt).First())
            .ToList();

        vault.IgnoredUpdateAppIds = (vault.IgnoredUpdateAppIds ?? new List<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        vault.AuditLogs = (vault.AuditLogs ?? new List<AuditLogEntry>())
            .Where(l => l != null)
            .ToList();
    }

    public static void NormalizeOverlaySettings(OverlaySettings overlay)
    {
        overlay.CornerIndex = Math.Clamp(overlay.CornerIndex, 0, 3);
        overlay.MarginX = Math.Clamp(overlay.MarginX, 0, 200);
        overlay.MarginY = Math.Clamp(overlay.MarginY, 0, 200);
        overlay.FontSize = Math.Clamp(overlay.FontSize, 9.0, 28.0);
        overlay.BackgroundOpacity = Math.Clamp(overlay.BackgroundOpacity, 0.0, 1.0);
        overlay.RefreshIntervalMs = Math.Clamp(overlay.RefreshIntervalMs, 250, 3000);
        if (string.IsNullOrWhiteSpace(overlay.HotkeyName))
            overlay.HotkeyName = "Alt+O";

        var allSections = Enum.GetValues<OverlaySectionId>();
        var cleanedOrder = (overlay.SectionOrder ?? new List<OverlaySectionId>())
            .Distinct()
            .ToList();
        foreach (var sec in allSections)
        {
            if (!cleanedOrder.Contains(sec))
                cleanedOrder.Add(sec);
        }
        overlay.SectionOrder = cleanedOrder;
    }
}

/// <summary>
/// Codificador binário autenticado para arquivos .pch (Cabeçalho PCH1 + GZip + AES-256-GCM).
/// </summary>
public static class PchFileCodec
{
    public const int MaxEncodedFileSizeBytes = 10 * 1024 * 1024;      // 10 MB
    public const int MaxDecompressedSizeBytes = 25 * 1024 * 1024;     // 25 MB

    private static readonly byte[] MagicHeader = Encoding.ASCII.GetBytes("PCH1");
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private static readonly byte[] Key = SHA256.HashData(
        Encoding.UTF8.GetBytes("PCControlHub::Vault::PCH1::8f9e4c2a-7b1d-4e6f-a3c8-5d0e1f2a9b4c"));

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    public static bool HasValidHeader(ReadOnlySpan<byte> data) =>
        data.Length >= MagicHeader.Length + NonceLength + TagLength &&
        data[..MagicHeader.Length].SequenceEqual(MagicHeader);

    public static byte[] Encode<T>(T value)
    {
        byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);
        byte[] compressed;
        using (var ms = new MemoryStream())
        {
            using (var gzip = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                gzip.Write(jsonBytes, 0, jsonBytes.Length);
            compressed = ms.ToArray();
        }

        byte[] nonce = new byte[NonceLength];
        RandomNumberGenerator.Fill(nonce);

        byte[] ciphertext = new byte[compressed.Length];
        byte[] tag = new byte[TagLength];

        using (var aes = new AesGcm(Key, TagLength))
            aes.Encrypt(nonce, compressed, ciphertext, tag, MagicHeader);

        byte[] output = new byte[MagicHeader.Length + NonceLength + TagLength + ciphertext.Length];
        Buffer.BlockCopy(MagicHeader, 0, output, 0, MagicHeader.Length);
        Buffer.BlockCopy(nonce, 0, output, MagicHeader.Length, NonceLength);
        Buffer.BlockCopy(tag, 0, output, MagicHeader.Length + NonceLength, TagLength);
        Buffer.BlockCopy(ciphertext, 0, output, MagicHeader.Length + NonceLength + TagLength, ciphertext.Length);
        return output;
    }

    public static T? Decode<T>(byte[] data) =>
        TryDecode<T>(data, out var value, out _) ? value : default;

    public static bool TryDecode<T>(byte[]? data, out T? value, out string? errorMessage)
    {
        value = default;
        errorMessage = null;

        if (data == null || data.Length == 0)
        {
            errorMessage = "O arquivo .pch está vazio.";
            return false;
        }

        if (data.Length > MaxEncodedFileSizeBytes)
        {
            errorMessage = $"O arquivo .pch excede o tamanho máximo suportado ({MaxEncodedFileSizeBytes / (1024 * 1024)} MB).";
            return false;
        }

        if (!HasValidHeader(data))
        {
            errorMessage = "Arquivo incompatível: o cabeçalho não pertence a um arquivo .pch válido.";
            return false;
        }

        try
        {
            var span = data.AsSpan();
            var nonce = span.Slice(MagicHeader.Length, NonceLength);
            var tag = span.Slice(MagicHeader.Length + NonceLength, TagLength);
            var ciphertext = span.Slice(MagicHeader.Length + NonceLength + TagLength);

            byte[] compressed = new byte[ciphertext.Length];
            using (var aes = new AesGcm(Key, TagLength))
                aes.Decrypt(nonce, ciphertext, tag, compressed, MagicHeader);

            using var input = new MemoryStream(compressed);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var decompressed = new MemoryStream();

            byte[] buffer = new byte[16384];
            int totalRead = 0;
            int read;
            while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
            {
                totalRead += read;
                if (totalRead > MaxDecompressedSizeBytes)
                {
                    errorMessage = "O conteúdo descomprimido do arquivo .pch excede o limite de segurança.";
                    return false;
                }
                decompressed.Write(buffer, 0, read);
            }

            decompressed.Position = 0;
            var deserialized = JsonSerializer.Deserialize<T>(decompressed, JsonOptions);
            if (deserialized == null)
            {
                errorMessage = "Estrutura interna do arquivo .pch está vazia ou malformada.";
                return false;
            }

            value = deserialized;
            return true;
        }
        catch (CryptographicException)
        {
            errorMessage = "Arquivo .pch corrompido, truncado ou adulterado (falha na verificação de integridade).";
            return false;
        }
        catch (InvalidDataException)
        {
            errorMessage = "Arquivo .pch corrompido (falha ao descomprimir dados).";
            return false;
        }
        catch (JsonException)
        {
            errorMessage = "Estrutura interna do arquivo .pch está malformada.";
            return false;
        }
        catch (Exception ex)
        {
            errorMessage = $"Não foi possível ler o arquivo .pch: {ex.Message}";
            return false;
        }
    }
}

/// <summary>
/// Repositório unificado de dados do aplicativo em arquivo único data.pch com migração e gravação transacional.
/// </summary>
public sealed class AppDataStore
{
    public const string VaultFileName = "data.pch";

    private readonly string _rootDirectory;
    private readonly string _vaultPath;
    private readonly object _sync = new();

    public string VaultPath => _vaultPath;

    public AppDataStore(string? baseDirectory = null)
    {
        _rootDirectory = baseDirectory ?? AppPaths.DataDirectory;
        Directory.CreateDirectory(_rootDirectory);
        _vaultPath = Path.Combine(_rootDirectory, VaultFileName);
    }

    public T Read<T>(Func<AppDataVault, T> reader)
    {
        lock (_sync)
        {
            var vault = LoadVaultInternal();
            return reader(vault);
        }
    }

    public void Update(Action<AppDataVault> mutator)
    {
        lock (_sync)
        {
            var vault = LoadVaultInternal();
            mutator(vault);
            SaveVaultTransactionalInternal(vault);
        }
    }

    public (bool Success, string? ErrorMessage) ReplaceVaultTransactionally(Func<AppDataVault, AppDataVault> transform)
    {
        lock (_sync)
        {
            string backupPath = _vaultPath + ".bak";
            bool hadOriginal = File.Exists(_vaultPath);

            try
            {
                var current = LoadVaultInternal();
                if (hadOriginal)
                    File.Copy(_vaultPath, backupPath, overwrite: true);

                var candidate = transform(current);
                var migration = VaultSchemaMigrator.ValidateAndMigrate(candidate);
                if (!migration.Success || migration.Vault == null)
                    return (false, migration.ErrorMessage ?? "Falha ao validar dados antes de gravar.");

                SaveVaultTransactionalInternal(migration.Vault);
                TryDeleteFile(backupPath);
                return (true, null);
            }
            catch (Exception ex)
            {
                // Rollback automático preservando os dados anteriores intactos
                if (hadOriginal && File.Exists(backupPath))
                {
                    try { File.Move(backupPath, _vaultPath, overwrite: true); }
                    catch { }
                }
                return (false, $"Falha na gravação transacional (dados anteriores preservados): {ex.Message}");
            }
            finally
            {
                TryDeleteFile(_vaultPath + ".tmp");
                TryDeleteFile(backupPath);
            }
        }
    }

    private AppDataVault LoadVaultInternal()
    {
        if (!File.Exists(_vaultPath))
            return new AppDataVault();

        try
        {
            byte[] bytes = File.ReadAllBytes(_vaultPath);
            if (!PchFileCodec.TryDecode<AppDataVault>(bytes, out var decoded, out _) || decoded == null)
                return new AppDataVault();

            int originalVersion = decoded.SchemaVersion;
            var migrated = VaultSchemaMigrator.ValidateAndMigrate(decoded);
            if (!migrated.Success || migrated.Vault == null)
                return new AppDataVault();

            if (migrated.Vault.SchemaVersion != originalVersion)
                SaveVaultTransactionalInternal(migrated.Vault);

            return migrated.Vault;
        }
        catch
        {
            return new AppDataVault();
        }
    }

    private void SaveVaultTransactionalInternal(AppDataVault vault)
    {
        Directory.CreateDirectory(_rootDirectory);
        vault.SchemaVersion = AppDataVault.CurrentSchemaVersion;
        byte[] encoded = PchFileCodec.Encode(vault);

        // Verifica integridade do payload codificado antes de substituir o arquivo oficial
        if (!PchFileCodec.TryDecode<AppDataVault>(encoded, out _, out string? verifyError))
            throw new InvalidOperationException($"Falha na autoverificação do arquivo .pch: {verifyError}");

        string tempPath = _vaultPath + ".tmp";
        File.WriteAllBytes(tempPath, encoded);
        File.Move(tempPath, _vaultPath, overwrite: true);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }
}
