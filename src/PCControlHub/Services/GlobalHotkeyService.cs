using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace PCControlHub.Services;

public sealed class GlobalHotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const int HotkeyId = 9001;

    private IntPtr _hwnd;
    private HwndSource? _source;
    private bool _isRegistered;

    public event Action? HotkeyPressed;

    public static (uint Modifiers, uint VirtualKey) ParseHotkey(string? hotkeyName)
    {
        if (string.IsNullOrWhiteSpace(hotkeyName))
            return (ModAlt, (uint)KeyInterop.VirtualKeyFromKey(Key.O));

        uint mods = 0;
        Key mainKey = Key.None;

        foreach (string rawPart in hotkeyName.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string part = rawPart.ToUpperInvariant();
            if (part is "CTRL" or "CONTROL") mods |= ModControl;
            else if (part == "ALT") mods |= ModAlt;
            else if (part == "SHIFT") mods |= ModShift;
            else if (Enum.TryParse<Key>(rawPart, ignoreCase: true, out var parsedKey))
                mainKey = parsedKey;
            else if (part.Length == 1 && char.IsDigit(part[0]))
                mainKey = Key.D0 + (part[0] - '0');
        }

        if (mainKey == Key.None)
            return (ModAlt, (uint)KeyInterop.VirtualKeyFromKey(Key.O));

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(mainKey);
        return vk != 0 ? (mods, vk) : (ModAlt, 0x4Fu);
    }

    public static string FormatHotkey(ModifierKeys modifiers, Key key)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");

        string keyName = key.ToString();
        if (key >= Key.D0 && key <= Key.D9)
            keyName = ((char)('0' + (key - Key.D0))).ToString();

        parts.Add(keyName);
        return string.Join("+", parts);
    }

    public bool Register(Window window, string hotkeyName = "Alt+O")
    {
        var helper = new WindowInteropHelper(window);
        IntPtr hwnd = helper.Handle;
        if (hwnd == IntPtr.Zero) return false;

        if (_isRegistered && _hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(_hwnd, HotkeyId);
            _isRegistered = false;
        }

        _hwnd = hwnd;
        if (_source == null)
        {
            _source = HwndSource.FromHwnd(_hwnd);
            _source?.AddHook(WndProc);
        }

        var (mods, vk) = ParseHotkey(hotkeyName);
        _isRegistered = RegisterHotKey(_hwnd, HotkeyId, mods, vk);
        return _isRegistered;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            HotkeyPressed?.Invoke();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_source != null)
        {
            _source.RemoveHook(WndProc);
            _source = null;
        }

        if (_isRegistered && _hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(_hwnd, HotkeyId);
            _isRegistered = false;
            _hwnd = IntPtr.Zero;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
