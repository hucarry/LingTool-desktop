using System.Runtime.InteropServices;

namespace ToolHub.App;

internal static class WindowsTaskbarIcon
{
    private const int ImageIcon = 1;
    private const int IconSmall = 0;
    private const int IconBig = 1;
    private const int LoadFromFile = 0x00000010;
    private const int LoadTransparent = 0x00000020;
    private const int WmSetIcon = 0x0080;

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

        var largeIcon = LoadImage(IntPtr.Zero, iconPath, ImageIcon, 32, 32, LoadFromFile | LoadTransparent);
        var smallIcon = LoadImage(IntPtr.Zero, iconPath, ImageIcon, 16, 16, LoadFromFile | LoadTransparent);

        if (largeIcon != IntPtr.Zero)
        {
            SendMessage(windowHandle, WmSetIcon, IconBig, largeIcon);
        }

        if (smallIcon != IntPtr.Zero)
        {
            SendMessage(windowHandle, WmSetIcon, IconSmall, smallIcon);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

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
