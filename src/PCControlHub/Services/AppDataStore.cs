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
    public double FreedMegabytes { get; set; }
    public int DeletedFiles { get; set; }
    public int PendingUpdatesCount { get; set; }
    public List<string> PendingUpdateNames { get; set; } = new();
    public bool IsDismissed { get; set; }
}

public sealed class AppDataVault
{
    public int SchemaVersion { get; set; } = 1;
    public AppSettingsData Settings { get; set; } = new();
    public List<GameProfile> GameProfiles { get; set; } = new();
    public List<InstalledAppRecord> InstalledApps { get; set; } = new();
    public List<string> IgnoredUpdateAppIds { get; set; } = new();
    public WeeklyCheckupSummary? LastWeeklyCheckup { get; set; }
    public List<AuditLogEntry> AuditLogs { get; set; } = new();
}

/// <summary>
/// Codificador binário autenticado para arquivos .pch (Cabeçalho PCH1 + GZip + AES-256-GCM).
/// </summary>
public static class PchFileCodec
{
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

    public static T? Decode<T>(byte[] data)
    {
        if (data == null || !HasValidHeader(data))
            return default;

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
            return JsonSerializer.Deserialize<T>(gzip, JsonOptions);
        }
        catch
        {
            return default;
        }
    }
}

/// <summary>
/// Repositório unificado de dados do aplicativo em arquivo único data.pch.
/// </summary>
public sealed class AppDataStore
{
    public const string VaultFileName = "data.pch";

    private static readonly string[] LegacyJsonFiles =
    {
        "settings.json",
        "game-profiles.json",
        "installed-apps.json",
        "audit-logs.json"
    };

    private readonly string _rootDirectory;
    private readonly string _vaultPath;
    private readonly bool _allowLegacyLocalAppDataFallback;
    private readonly object _sync = new();

    public string VaultPath => _vaultPath;

    public AppDataStore(string? baseDirectory = null)
    {
        _allowLegacyLocalAppDataFallback = baseDirectory == null;
        _rootDirectory = baseDirectory ?? AppPaths.DataDirectory;
        Directory.CreateDirectory(_rootDirectory);
        _vaultPath = Path.Combine(_rootDirectory, VaultFileName);

        MigrateLegacyJsonFilesIfNeeded();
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
            SaveVaultInternal(vault);
        }
    }

    private AppDataVault LoadVaultInternal()
    {
        if (!File.Exists(_vaultPath))
            return new AppDataVault();

        try
        {
            byte[] bytes = File.ReadAllBytes(_vaultPath);
            return PchFileCodec.Decode<AppDataVault>(bytes) ?? new AppDataVault();
        }
        catch
        {
            return new AppDataVault();
        }
    }

    private void SaveVaultInternal(AppDataVault vault)
    {
        Directory.CreateDirectory(_rootDirectory);
        byte[] encoded = PchFileCodec.Encode(vault);
        string tempPath = _vaultPath + ".tmp";
        File.WriteAllBytes(tempPath, encoded);
        File.Move(tempPath, _vaultPath, overwrite: true);
    }

    private void MigrateLegacyJsonFilesIfNeeded()
    {
        lock (_sync)
        {
            if (File.Exists(_vaultPath))
                return;

            var vault = new AppDataVault();
            bool migratedAny = false;

            if (TryReadLegacyJson<AppSettingsData>("settings.json", out var settings) && settings != null)
            {
                vault.Settings = settings;
                migratedAny = true;
            }

            if (TryReadLegacyJson<List<GameProfile>>("game-profiles.json", out var profiles) && profiles != null)
            {
                vault.GameProfiles = profiles;
                migratedAny = true;
            }

            if (TryReadLegacyJson<List<InstalledAppRecord>>("installed-apps.json", out var installed) && installed != null)
            {
                vault.InstalledApps = installed;
                migratedAny = true;
            }

            if (TryReadLegacyJson<List<AuditLogEntry>>("audit-logs.json", out var logs) && logs != null)
            {
                vault.AuditLogs = logs;
                migratedAny = true;
            }

            if (!migratedAny)
                return;

            SaveVaultInternal(vault);

            // Remove os arquivos JSON legados após a migração bem-sucedida para data.pch
            foreach (string fileName in LegacyJsonFiles)
            {
                try
                {
                    string path = Path.Combine(_rootDirectory, fileName);
                    if (File.Exists(path))
                        File.Delete(path);
                }
                catch
                {
                    // Ignora se algum arquivo legado estiver bloqueado
                }
            }
        }
    }

    private bool TryReadLegacyJson<T>(string fileName, out T? result)
    {
        result = default;
        var candidates = new List<string> { Path.Combine(_rootDirectory, fileName) };

        if (_allowLegacyLocalAppDataFallback)
        {
            candidates.Add(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PCControlHub",
                fileName));
        }

        foreach (string path in candidates)
        {
            if (!File.Exists(path)) continue;
            try
            {
                string json = File.ReadAllText(path);
                result = JsonSerializer.Deserialize<T>(json);
                if (result != null)
                    return true;
            }
            catch
            {
                // Continua tentando o próximo candidato
            }
        }

        return false;
    }
}
