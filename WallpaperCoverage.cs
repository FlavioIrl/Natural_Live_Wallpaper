using System.Runtime.InteropServices;
using System.Text;

namespace NaturalLifeWallpaper;

internal static class WallpaperCoverage
{
    private delegate bool EnumWindowsCallback(IntPtr window, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out WindowRect bounds);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    public static bool IsOtherAppFocused()
    {
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window))
            return false;

        GetWindowThreadProcessId(window, out uint processId);
        if (processId == Environment.ProcessId) return false;

        var name = new StringBuilder(128);
        GetClassName(window, name, name.Capacity);
        return name.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow");
    }

    public static bool IsPrimaryFullscreen()
    {
        var screen = Screen.PrimaryScreen;
        IntPtr window = GetForegroundWindow();
        if (screen is null || window == IntPtr.Zero || IsIconic(window) || !GetWindowRect(window, out var rect))
            return false;

        var name = new StringBuilder(128);
        GetClassName(window, name, name.Capacity);
        return name.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd") &&
            Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom).Contains(screen.Bounds);
    }

    public static void Update(IReadOnlyList<WallpaperForm> wallpapers)
    {
        const int extendedStyle = -20;
        const long transparentOrLayered = 0x20 | 0x80000;
        const int dwmCloaked = 14;
        var visibleAreas = wallpapers.Select(form => new Region(form.Monitor.WorkingArea)).ToArray();
        using var identity = new System.Drawing.Drawing2D.Matrix();
        var className = new StringBuilder(128);
        try
        {
            EnumWindows((window, _) =>
            {
                if (wallpapers.Any(form => form.DesktopHost == window))
                    return false;

                if (!IsWindowVisible(window) || IsIconic(window) ||
                    (GetWindowLongPtr(window, extendedStyle).ToInt64() & transparentOrLayered) != 0 ||
                    (DwmGetWindowAttribute(window, dwmCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0))
                    return true;

                GetClassName(window, className, className.Capacity);
                if (className.ToString() is "Progman" or "WorkerW" ||
                    !GetWindowRect(window, out WindowRect rect))
                    return true;

                var covered = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
                foreach (Region area in visibleAreas)
                    area.Exclude(covered);
                return true;
            }, IntPtr.Zero);

            for (int index = 0; index < wallpapers.Count; index++)
                wallpapers[index].IsCovered = visibleAreas[index].GetRegionScans(identity).Length == 0;
        }
        finally
        {
            foreach (Region area in visibleAreas)
                area.Dispose();
        }
    }
}
