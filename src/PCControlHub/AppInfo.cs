using System.Reflection;

namespace PCControlHub;

/// <summary>
/// Informações globais da aplicação extraídas dinamicamente dos metadados do projeto (.csproj).
/// Fonte única de verdade para versão semântica.
/// </summary>
public static class AppInfo
{
    private static string? _version;

    public const string ProductName = "PC Control Hub";
    public const string GitHubOwner = "MathAmorim";
    public const string GitHubRepo = "PC-Control-Hub";

    /// <summary>
    /// Versão semântica da aplicação definida na tag &lt;Version&gt; do .csproj.
    /// </summary>
    public static string Version
    {
        get
        {
            if (_version != null)
                return _version;

            try
            {
                var assembly = typeof(AppInfo).Assembly;
                var infoVer = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

                if (!string.IsNullOrWhiteSpace(infoVer))
                {
                    int plusIndex = infoVer.IndexOf('+');
                    _version = plusIndex > 0 ? infoVer[..plusIndex] : infoVer;
                    return _version;
                }

                var ver = assembly.GetName().Version;
                if (ver != null)
                {
                    _version = $"{ver.Major}.{ver.Minor}.{ver.Build}";
                    return _version;
                }
            }
            catch
            {
                // Fallback seguro caso atributos de assembly não estejam acessíveis
            }

            _version = "0.0.0";
            return _version;
        }
    }
}
