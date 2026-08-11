using System.Runtime.InteropServices;

namespace ToolHub.App;

internal static class WindowsTaskbarIcon
{
    private const uint ImageIcon = 1;
    private const nuint IconSmall = 0;
    private const nuint IconBig = 1;
    private const uint LoadFromFile = 0x00000010;
    private const uint WmSetIcon = 0x0080;

    // GetSystemMetrics indices
    private const int SmCxIcon = 11;   // Large icon width (usually 32, but DPI-scaled)
    private const int SmCyIcon = 12;   // Large icon height
    private const int SmCxSmIcon = 49; // Small icon width (usually 16, but DPI-scaled)
    private const int SmCySmIcon = 50; // Small icon height

    internal static void SetAppUserModelId(string appUserModelId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        SetCurrentProcessExplicitAppUserModelID(appUserModelId);
    }

    internal static void ApplyWindowIcon(IntPtr windowHandle, string iconPath)
    {
        if (!OperatingSystem.IsWindows() || windowHandle == IntPtr.Zero || !File.Exists(iconPath))
        {
            return;
        }

        // Use system metrics to get the correct icon sizes for current DPI scaling.
        // On high-DPI displays, SM_CXICON may return 48 or 64 instead of the default 32.
        var bigW = GetSystemMetrics(SmCxIcon);
        var bigH = GetSystemMetrics(SmCyIcon);
        var smallW = GetSystemMetrics(SmCxSmIcon);
        var smallH = GetSystemMetrics(SmCySmIcon);

        // Fallback to standard sizes if GetSystemMetrics returns 0
        if (bigW <= 0) bigW = 32;
        if (bigH <= 0) bigH = 32;
        if (smallW <= 0) smallW = 16;
        if (smallH <= 0) smallH = 16;

        var largeIcon = LoadImage(IntPtr.Zero, iconPath, ImageIcon, bigW, bigH, LoadFromFile);
        var smallIcon = LoadImage(IntPtr.Zero, iconPath, ImageIcon, smallW, smallH, LoadFromFile);

        if (smallIcon != IntPtr.Zero)
        {
            SendMessage(windowHandle, WmSetIcon, IconSmall, smallIcon);
        }

        if (largeIcon != IntPtr.Zero)
        {
            SendMessage(windowHandle, WmSetIcon, IconBig, largeIcon);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(
        IntPtr hinst,
        string lpszName,
        uint uType,
        int cxDesired,
        int cyDesired,
        uint fuLoad
    );

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, nuint wParam, IntPtr lParam);
}
