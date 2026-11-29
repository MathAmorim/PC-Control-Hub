namespace PCControlHub.Models;

public enum AuditRevertType
{
    None,
    PowerPlan,
    RegistryValue,
    StartupEntry
}

public sealed class AuditLogEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
    public string Category { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? PreviousValue { get; set; }
    public string? NewValue { get; set; }
    public AuditRevertType RevertType { get; set; } = AuditRevertType.None;
    public bool IsReversible { get; set; }
    public bool IsReverted { get; set; }

    public string FormattedTimestamp => Timestamp.LocalDateTime.ToString("dd/MM/yyyy HH:mm:ss");
}
