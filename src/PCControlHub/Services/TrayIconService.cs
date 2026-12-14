using System.IO;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace PCControlHub.Services;

public sealed class TrayIconService : IDisposable
{
    private Forms.NotifyIcon? _notifyIcon;

    public event Action? RestoreRequested;
    public event Action? ToggleOverlayRequested;
    public event Action? ExitRequested;

    public void Initialize()
    {
        if (_notifyIcon != null) return;

        Drawing.Icon? icon = null;
        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                icon = Drawing.Icon.ExtractAssociatedIcon(exePath);
        }
        catch { }

        icon ??= Drawing.SystemIcons.Application;

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Abrir PC Control Hub", null, (_, _) => RestoreRequested?.Invoke());
        menu.Items.Add("Ligar / Desligar Overlay", null, (_, _) => ToggleOverlayRequested?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => ExitRequested?.Invoke());

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = icon,
            Text = $"{AppInfo.ProductName} v{AppInfo.Version}",
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => RestoreRequested?.Invoke();
    }

    public void ShowBalloon(string title, string text)
    {
        _notifyIcon?.ShowBalloonTip(2500, title, text, Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (_notifyIcon != null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
    }
}
