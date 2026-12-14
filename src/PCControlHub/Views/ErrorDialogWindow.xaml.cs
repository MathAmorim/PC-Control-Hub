using System.Diagnostics;
using System.IO;
using System.Windows;
using PCControlHub.Models;

namespace PCControlHub.Views;

public partial class ErrorDialogWindow : Window
{
    private readonly string _logPath;

    public ErrorDialogWindow(AppErrorCode code, string detail, string logPath)
    {
        InitializeComponent();
        _logPath = logPath;

        var desc = AppErrorCatalog.Get(code);
        Title = $"{AppInfo.ProductName} · {desc.Code}";
        CodeText.Text = desc.Code;
        TitleText.Text = desc.Title;
        SuggestedActionText.Text = desc.SuggestedAction;
        DetailsBox.Text = string.IsNullOrWhiteSpace(detail) ? desc.Title : detail;
        LogPathText.Text = logPath;
    }

    private void OnOpenLogFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (File.Exists(_logPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_logPath}\"") { UseShellExecute = true });
            }
            else
            {
                string? dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
                }
            }
        }
        catch
        {
            // Mantém o diálogo aberto mesmo se o Explorer não responder
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
