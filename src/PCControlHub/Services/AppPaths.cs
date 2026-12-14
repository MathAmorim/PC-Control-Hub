using System.IO;

namespace PCControlHub.Services;

/// <summary>
/// Caminhos centralizados em %ProgramData%\PCControlHub para que dados e logs
/// gravados pelo processo elevado continuem acessíveis ao usuário padrão no Explorer.
/// </summary>
public static class AppPaths
{
    public static string DataDirectory
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "PCControlHub");
            Directory.CreateDirectory(dir);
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
}
