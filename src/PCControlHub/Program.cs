using PCControlHub.Services;

namespace PCControlHub;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--telemetry-service", StringComparison.OrdinalIgnoreCase)))
        {
            TelemetryWindowsService.RunAsService();
            return 0;
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
