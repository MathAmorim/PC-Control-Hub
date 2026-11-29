using System.IO;
using PCControlHub.Models;

namespace PCControlHub.Services;

public sealed class CleanupService
{
    private readonly AuditLoggerService _logger;

    public CleanupService(AuditLoggerService logger)
    {
        _logger = logger;
    }

    public Task<CleanupSummary> ScanAsync() => Task.Run(() =>
    {
        var paths = GetSafeTempDirectories();
        long totalBytes = 0;
        int fileCount = 0;

        foreach (string dir in paths)
        {
            if (!Directory.Exists(dir)) continue;

            try
            {
                foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        var info = new FileInfo(file);
                        totalBytes += info.Length;
                        fileCount++;
                    }
                    catch { }
                }
            }
            catch { }
        }

        return new CleanupSummary(totalBytes, fileCount, paths);
    });

    public Task<(long FreedBytes, int DeletedFiles)> CleanTempFilesAsync() => Task.Run(() =>
    {
        var paths = GetSafeTempDirectories();
        long freedBytes = 0;
        int deletedFiles = 0;

        foreach (string dir in paths)
        {
            if (!Directory.Exists(dir)) continue;

            foreach (string file in SafeEnumerateFiles(dir))
            {
                try
                {
                    var info = new FileInfo(file);
                    long len = info.Length;
                    info.Delete();
                    freedBytes += len;
                    deletedFiles++;
                }
                catch
                {
                    // Arquivos em uso pelo sistema são ignorados com segurança
                }
            }

            foreach (string subDir in SafeEnumerateDirectories(dir))
            {
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(subDir).Any())
                        Directory.Delete(subDir, false);
                }
                catch { }
            }
        }

        double freedMb = freedBytes / 1024d / 1024d;
        _logger.RecordAction(
            "Limpeza",
            "Limpeza de arquivos temporários",
            newValue: $"{deletedFiles} arquivo(s) removido(s) · {freedMb:F1} MB liberados");

        return (freedBytes, deletedFiles);
    });

    private static IReadOnlyList<string> GetSafeTempDirectories()
    {
        var list = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string userTemp = Path.GetTempPath();
        if (!string.IsNullOrWhiteSpace(userTemp))
            list.Add(Path.GetFullPath(userTemp));

        string winTemp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
        if (!string.IsNullOrWhiteSpace(winTemp))
            list.Add(Path.GetFullPath(winTemp));

        return list.ToList();
    }

    private static IEnumerable<string> SafeEnumerateFiles(string root)
    {
        try { return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string root)
    {
        try { return Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).ToList(); }
        catch { return Array.Empty<string>(); }
    }
}
