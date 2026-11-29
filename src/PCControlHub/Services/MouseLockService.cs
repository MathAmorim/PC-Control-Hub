using System.Runtime.InteropServices;
using System.Windows;

namespace PCControlHub.Services;

public sealed class MouseLockService
{
    public bool IsLocked { get; private set; }

    public bool LockToElement(FrameworkElement element)
    {
        try
        {
            var topLeft = element.PointToScreen(new Point(0, 0));
            var bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));

            var rect = new RECT
            {
                Left = (int)Math.Ceiling(topLeft.X) + 1,
                Top = (int)Math.Ceiling(topLeft.Y) + 1,
                Right = (int)Math.Floor(bottomRight.X) - 1,
                Bottom = (int)Math.Floor(bottomRight.Y) - 1
            };

            if (rect.Right <= rect.Left || rect.Bottom <= rect.Top)
                return false;

            IsLocked = ClipCursor(ref rect);
            return IsLocked;
        }
        catch
        {
            IsLocked = false;
            return false;
        }
    }

    public void Unlock()
    {
        if (!IsLocked) return;
        ClipCursor(IntPtr.Zero);
        IsLocked = false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClipCursor(ref RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClipCursor(IntPtr lpRect);
}
