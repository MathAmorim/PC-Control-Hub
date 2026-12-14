using System.IO;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class AuditLoggerService
{
    private readonly AppDataStore _store;
    private readonly string _textLogPath;
    private readonly object _sync = new();

    public event Action? LogsChanged;

    public AuditLoggerService(AppDataStore store, string? baseDirectory = null)
    {
        _store = store;
        string root = baseDirectory ?? AppPaths.DataDirectory;
        Directory.CreateDirectory(Path.Combine(root, "logs"));
        _textLogPath = Path.Combine(root, "logs", "app.log");
    }

    public AuditLoggerService(string? baseDirectory = null)
        : this(new AppDataStore(baseDirectory), baseDirectory)
    {
    }

    public IReadOnlyList<AuditLogEntry> GetEntries()
    {
        lock (_sync)
        {
            return _store.Read(vault => (vault.AuditLogs ?? new List<AuditLogEntry>())
                .OrderByDescending(e => e.Timestamp)
                .ToList());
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
            _store.Update(vault =>
            {
                vault.AuditLogs ??= new List<AuditLogEntry>();
                vault.AuditLogs.Insert(0, entry);
            });
            AppendTextLog($"[{entry.Category}] {entry.Action} | Prev={previousValue ?? "-"} | New={newValue ?? "-"}");
        }

        LogsChanged?.Invoke();
        return entry;
    }

    public void MarkReverted(string entryId)
    {
        lock (_sync)
        {
            AuditLogEntry? reverted = null;
            _store.Update(vault =>
            {
                var target = vault.AuditLogs?.FirstOrDefault(e => e.Id == entryId);
                if (target == null) return;
                target.IsReverted = true;
                reverted = target;
            });

            if (reverted != null)
                AppendTextLog($"[REVERT] Ação '{reverted.Action}' ({reverted.Id}) revertida para '{reverted.PreviousValue}'.");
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
