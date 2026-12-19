using System.IO;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace PCControlHub.Services;

public sealed class TrayIconService : IDisposable
{
    private Forms.NotifyIcon? _notifyIcon;
    private Forms.ToolStripMenuItem? _monitorItem;
    private Forms.ToolStripMenuItem? _startWithWindowsItem;
    private Forms.ToolStripMenuItem? _startMinimizedItem;

    public event Action? RestoreRequested;
    public event Action? TogglePerformanceMonitorRequested;
    public event Action? ToggleStartWithWindowsRequested;
    public event Action? ToggleStartMinimizedRequested;
    public event Action? MenuOpening;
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
        menu.Opening += (_, _) => MenuOpening?.Invoke();

        menu.Items.Add("Abrir PC Control Hub", null, (_, _) => RestoreRequested?.Invoke());

        _monitorItem = new Forms.ToolStripMenuItem("Monitor de Desempenho")
        {
            CheckOnClick = false
        };
        _monitorItem.Click += (_, _) => TogglePerformanceMonitorRequested?.Invoke();
        menu.Items.Add(_monitorItem);

        menu.Items.Add(new Forms.ToolStripSeparator());

        _startWithWindowsItem = new Forms.ToolStripMenuItem("Iniciar com o Windows")
        {
            CheckOnClick = false
        };
        _startWithWindowsItem.Click += (_, _) => ToggleStartWithWindowsRequested?.Invoke();
        menu.Items.Add(_startWithWindowsItem);

        _startMinimizedItem = new Forms.ToolStripMenuItem("Iniciar minimizado")
        {
            CheckOnClick = false,
            Enabled = false
        };
        _startMinimizedItem.Click += (_, _) => ToggleStartMinimizedRequested?.Invoke();
        menu.Items.Add(_startMinimizedItem);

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

    public void UpdateState(bool isPerformanceMonitorActive, bool startWithWindows, bool startMinimized)
    {
        if (_monitorItem != null)
            _monitorItem.Checked = isPerformanceMonitorActive;

        if (_startWithWindowsItem != null)
            _startWithWindowsItem.Checked = startWithWindows;

        if (_startMinimizedItem != null)
        {
            _startMinimizedItem.Checked = startWithWindows && startMinimized;
            _startMinimizedItem.Enabled = startWithWindows;
        }
    }

    public void Dispose()
    {
        if (_notifyIcon != null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
        _monitorItem = null;
        _startWithWindowsItem = null;
        _startMinimizedItem = null;
    }
}
