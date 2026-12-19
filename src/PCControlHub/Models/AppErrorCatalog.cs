namespace PCControlHub.Models;

public enum AppErrorCode
{
    // PCH-1000: Sistema, Startup & Crash Handlers
    UiThreadUnhandled = 1001,
    DomainUnhandled = 1002,
    BackgroundTaskUnobserved = 1003,
    StartupFailure = 1004,
    AutoStartConfigFailed = 1005,

    // PCH-2000: Hardware, Sensores & Dependências
    HardwareSensorOpenFailed = 2001,
    PawnIOInstallFailed = 2002,
    WmiQueryFailed = 2003,

    // PCH-3000: Memória, Restauração & Manutenção
    StandbyPrivilegeFailed = 3001,
    StandbyPurgeApiFailed = 3002,
    RestorePointFailed = 3003,
    PowerPlanChangeFailed = 3004,
    MaintenanceCommandFailed = 3005,
    WeeklyScheduleFailed = 3006,

    // PCH-4000: Registro, Debloat & Inicialização
    RegistryWriteFailed = 4001,
    RegistryRevertFailed = 4002,
    StartupEntryToggleFailed = 4003,
    BloatwareRemovalFailed = 4004,

    // PCH-5000: Pacotes, Atualizador & Backup
    PackageInstallFailed = 5001,
    UpdateCheckFailed = 5002,
    UpdateInstallFailed = 5003,
    ProfileImportExportFailed = 5004,

    // PCH-6000: Overlay, ETW & Atalhos
    EtwSessionFailed = 6001,
    GlobalHotkeyRegisterFailed = 6002,
    MouseLockFailed = 6003
}

public sealed record AppErrorDescriptor(string Code, string Title, string SuggestedAction);

public static class AppErrorCatalog
{
    private static readonly IReadOnlyDictionary<AppErrorCode, AppErrorDescriptor> Catalog =
        new Dictionary<AppErrorCode, AppErrorDescriptor>
        {
            [AppErrorCode.UiThreadUnhandled] = new("PCH-1001", "Erro inesperado na interface", "Consulte o arquivo de log e tente novamente."),
            [AppErrorCode.DomainUnhandled] = new("PCH-1002", "Erro inesperado em processo interno", "Consulte o arquivo de log e reinicie o aplicativo."),
            [AppErrorCode.BackgroundTaskUnobserved] = new("PCH-1003", "Falha em tarefa em segundo plano", "Verifique o log para detalhes técnicos."),
            [AppErrorCode.StartupFailure] = new("PCH-1004", "Falha ao iniciar o aplicativo", "Verifique permissões de administrador e integridade dos arquivos."),
            [AppErrorCode.AutoStartConfigFailed] = new("PCH-1005", "Falha ao configurar inicialização com o Windows", "Verifique se o aplicativo está rodando como administrador."),

            [AppErrorCode.HardwareSensorOpenFailed] = new("PCH-2001", "Falha ao inicializar leitura de sensores", "Verifique se o driver PawnIO está disponível e execute como administrador."),
            [AppErrorCode.PawnIOInstallFailed] = new("PCH-2002", "Falha ao instalar o driver PawnIO", "Verifique a conexão com a internet e tente novamente."),
            [AppErrorCode.WmiQueryFailed] = new("PCH-2003", "Falha ao consultar informações de hardware", "Verifique se o serviço WMI do Windows está ativo."),

            [AppErrorCode.StandbyPrivilegeFailed] = new("PCH-3001", "Permissão insuficiente para limpar memória standby", "Execute o aplicativo como administrador."),
            [AppErrorCode.StandbyPurgeApiFailed] = new("PCH-3002", "Falha ao limpar memória em standby", "Tente novamente com privilégios elevados."),
            [AppErrorCode.RestorePointFailed] = new("PCH-3003", "Falha ao criar ponto de restauração", "Verifique se a Proteção do Sistema está habilitada no Windows."),
            [AppErrorCode.PowerPlanChangeFailed] = new("PCH-3004", "Falha ao alterar plano de energia", "Confirme se o plano selecionado ainda existe no Windows."),
            [AppErrorCode.MaintenanceCommandFailed] = new("PCH-3005", "Falha na rotina de manutenção do Windows", "Consulte a saída do comando e tente novamente como administrador."),
            [AppErrorCode.WeeklyScheduleFailed] = new("PCH-3006", "Falha ao configurar revisão semanal", "Verifique se o Agendador de Tarefas do Windows está ativo."),

            [AppErrorCode.RegistryWriteFailed] = new("PCH-4001", "Falha ao aplicar ajuste no sistema", "Execute como administrador e verifique políticas locais."),
            [AppErrorCode.RegistryRevertFailed] = new("PCH-4002", "Falha ao reverter ajuste do sistema", "Verifique se a configuração ainda está acessível no registro."),
            [AppErrorCode.StartupEntryToggleFailed] = new("PCH-4003", "Falha ao alterar item de inicialização", "Verifique permissões de administrador para itens globais."),
            [AppErrorCode.BloatwareRemovalFailed] = new("PCH-4004", "Falha ao remover aplicativo pré-instalado", "Alguns pacotes protegidos pelo Windows não podem ser removidos."),

            [AppErrorCode.PackageInstallFailed] = new("PCH-5001", "Falha ao instalar aplicativo", "Verifique sua conexão e se o instalador de pacotes está atualizado."),
            [AppErrorCode.UpdateCheckFailed] = new("PCH-5002", "Falha ao verificar atualizações", "Verifique sua conexão com a internet e tente novamente."),
            [AppErrorCode.UpdateInstallFailed] = new("PCH-5003", "Falha ao baixar ou iniciar atualização", "Tente novamente ou baixe o instalador manualmente na página de releases."),
            [AppErrorCode.ProfileImportExportFailed] = new("PCH-5004", "Falha ao importar ou exportar configurações", "Verifique se o arquivo .pch é válido e acessível."),

            [AppErrorCode.EtwSessionFailed] = new("PCH-6001", "Falha ao iniciar leitura de FPS", "Execute como administrador para habilitar a captura de quadros."),
            [AppErrorCode.GlobalHotkeyRegisterFailed] = new("PCH-6002", "Atalho global já está em uso", "Escolha outra combinação de teclas na aba Monitor de Desempenho."),
            [AppErrorCode.MouseLockFailed] = new("PCH-6003", "Falha ao travar cursor na área de teste", "Verifique se a janela está visível e em foco.")
        };

    public static AppErrorDescriptor Get(AppErrorCode code) => Catalog[code];

    public static string CodeOf(AppErrorCode code) => Catalog[code].Code;

    public static string GetCodeString(AppErrorCode code) => CodeOf(code);

    public static string FormatMessage(AppErrorCode code, string? detail = null)
    {
        var desc = Catalog[code];
        return string.IsNullOrWhiteSpace(detail)
            ? $"[{desc.Code}] {desc.Title}."
            : $"[{desc.Code}] {desc.Title}: {detail}";
    }

    public static IReadOnlyDictionary<AppErrorCode, AppErrorDescriptor> GetAll() => Catalog;
}
