using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PCControlHub.Services;

public sealed class SingleInstanceService : IDisposable
{
    private const string MutexName = @"Global\PCControlHub_SingleInstance_Mutex";
    private const string RestoreMessageName = "PCControlHub_RestoreExistingInstance";
    private static readonly IntPtr HwndBroadcast = new(0xFFFF);
    private const uint MsgFltAllow = 1;

    private Mutex? _mutex;
    private readonly uint _restoreMessageId;

    public SingleInstanceService()
    {
        _restoreMessageId = RegisterWindowMessage(RestoreMessageName);
    }

    public static bool IsAlreadyRunning()
    {
        try
        {
            if (Mutex.TryOpenExisting(MutexName, out var existing))
            {
                existing.Dispose();
                return true;
            }
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // Mutex existe e pertence a uma instância elevada em execução
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool TryAcquirePrimary()
    {
        try
        {
            _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
            if (!createdNew)
            {
                _mutex.Dispose();
                _mutex = null;
                return false;
            }
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void NotifyExistingInstanceToRestore()
    {
        if (_restoreMessageId != 0)
            PostMessage(HwndBroadcast, _restoreMessageId, IntPtr.Zero, IntPtr.Zero);
    }

    public void AttachRestoreHook(Window window, Action onRestoreRequested)
    {
        if (_restoreMessageId == 0) return;

        void RegisterHook()
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            ChangeWindowMessageFilterEx(hwnd, _restoreMessageId, MsgFltAllow, IntPtr.Zero);
            var source = HwndSource.FromHwnd(hwnd);
            source?.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
            {
                if ((uint)msg == _restoreMessageId)
                {
                    onRestoreRequested();
                    handled = true;
                }
                return IntPtr.Zero;
            });
        }

        var helper = new WindowInteropHelper(window);
        if (helper.Handle == IntPtr.Zero)
            helper.EnsureHandle();
        RegisterHook();
    }

    public void Dispose()
    {
        if (_mutex != null)
        {
            try { _mutex.ReleaseMutex(); } catch { }
            _mutex.Dispose();
            _mutex = null;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint msg, uint action, IntPtr changeInfo);
}
