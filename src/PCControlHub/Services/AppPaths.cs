using System.IO;

namespace PCControlHub.Services;

/// <summary>
/// Caminhos centralizados em %LocalAppData%\PCControlHub para permitir leitura e gravação
/// tanto em modo de usuário padrão (asInvoker) quanto via auxiliar elevado sob demanda.
/// </summary>
public static class AppPaths
{
    private static bool _programDataMigrationChecked;

    public static string DataDirectory
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PCControlHub");
            Directory.CreateDirectory(dir);
            MigrateProgramDataVaultIfNeeded(dir);
            return dir;
        }
    }

    public static string LogsDirectory
    {
        get
        {
            string dir = Path.Combine(DataDirectory, "logs");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static void MigrateProgramDataVaultIfNeeded(string targetDir)
    {
        if (_programDataMigrationChecked) return;
        _programDataMigrationChecked = true;

        try
        {
            string targetVault = Path.Combine(targetDir, AppDataStore.VaultFileName);
            if (File.Exists(targetVault)) return;

            string programDataVault = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "PCControlHub",
                AppDataStore.VaultFileName);

            if (File.Exists(programDataVault))
                File.Copy(programDataVault, targetVault, overwrite: false);
        }
        catch
        {
            // Migração oportunista: ignora se o diretório antigo não estiver acessível
        }
    }
}
