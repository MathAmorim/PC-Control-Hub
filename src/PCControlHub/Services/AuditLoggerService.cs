using System.IO;
using System.Text.Json;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class AuditLoggerService
{
    private readonly string _auditFilePath;
    private readonly string _textLogPath;
    private readonly object _sync = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public event Action? LogsChanged;

    public AuditLoggerService(string? baseDirectory = null)
    {
        string root = baseDirectory ?? AppPaths.DataDirectory;

        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "logs"));
        if (baseDirectory == null)
            AppPaths.MigrateLegacyFileIfNeeded(root, "audit-logs.json");

        _auditFilePath = Path.Combine(root, "audit-logs.json");
        _textLogPath = Path.Combine(root, "logs", "app.log");
    }

    public IReadOnlyList<AuditLogEntry> GetEntries()
    {
        lock (_sync)
        {
            return LoadInternal()
                .OrderByDescending(e => e.Timestamp)
                .ToList();
        }
    }

    public AuditLogEntry RecordAction(
        string category,
        string action,
        string? previousValue = null,
        string? newValue = null,
        AuditRevertType revertType = AuditRevertType.None)
    {
        var entry = new AuditLogEntry
        {
            Category = category,
            Action = action,
            PreviousValue = previousValue,
            NewValue = newValue,
            RevertType = revertType,
            IsReversible = revertType != AuditRevertType.None && !string.IsNullOrWhiteSpace(previousValue)
        };

        lock (_sync)
        {
            var entries = LoadInternal();
            entries.Insert(0, entry);
            SaveInternal(entries);
            AppendTextLog($"[{entry.Category}] {entry.Action} | Prev={previousValue ?? "-"} | New={newValue ?? "-"}");
        }

        LogsChanged?.Invoke();
        return entry;
    }

    public void MarkReverted(string entryId)
    {
        lock (_sync)
        {
            var entries = LoadInternal();
            var target = entries.FirstOrDefault(e => e.Id == entryId);
            if (target == null) return;

            target.IsReverted = true;
            SaveInternal(entries);
            AppendTextLog($"[REVERT] Ação '{target.Action}' ({target.Id}) revertida para '{target.PreviousValue}'.");
        }

        LogsChanged?.Invoke();
    }

    public void LogDiagnostic(string message)
    {
        lock (_sync)
        {
            AppendTextLog($"[DIAG] {message}");
        }
    }

    private List<AuditLogEntry> LoadInternal()
    {
        if (!File.Exists(_auditFilePath))
            return new List<AuditLogEntry>();

        try
        {
            string json = File.ReadAllText(_auditFilePath);
            return JsonSerializer.Deserialize<List<AuditLogEntry>>(json) ?? new List<AuditLogEntry>();
        }
        catch
        {
            return new List<AuditLogEntry>();
        }
    }

    private void SaveInternal(List<AuditLogEntry> entries)
    {
        string json = JsonSerializer.Serialize(entries, JsonOptions);
        File.WriteAllText(_auditFilePath, json);
    }

    private void AppendTextLog(string line)
    {
        try
        {
            string entry = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] [v{AppInfo.Version}] {line}{Environment.NewLine}";
            File.AppendAllText(_textLogPath, entry);
        }
        catch
        {
            // Evita falha fatal se o arquivo de log estiver bloqueado externamente
        }
    }
}
