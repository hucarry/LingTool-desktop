using System.Runtime.InteropServices;

namespace ToolHub.App;

internal sealed class WindowThemeService
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    private readonly object _syncRoot = new();
    private IntPtr _windowHandle;
    private string _theme = "dark";

    internal void Attach(IntPtr windowHandle)
    {
        lock (_syncRoot)
        {
            _windowHandle = windowHandle;
            ApplyCurrentTheme();
        }
    }

    internal void Apply(string theme)
    {
        if (theme is not ("dark" or "light"))
        {
            throw new ArgumentOutOfRangeException(nameof(theme), theme, "Window theme must be dark or light.");
        }

        lock (_syncRoot)
        {
            _theme = theme;
            ApplyCurrentTheme();
        }
    }

    internal static WindowTitleBarPalette ResolvePalette(string theme)
    {
        return theme == "light"
            ? new WindowTitleBarPalette(
                IsDark: false,
                CaptionColor: ToColorRef(0xF3, 0xF6, 0xFB),
                TextColor: ToColorRef(0x1F, 0x29, 0x37),
                BorderColor: ToColorRef(0xD5, 0xDC, 0xE8)
            )
            : new WindowTitleBarPalette(
                IsDark: true,
                CaptionColor: ToColorRef(0x25, 0x25, 0x26),
                TextColor: ToColorRef(0xCC, 0xCC, 0xCC),
                BorderColor: ToColorRef(0x3C, 0x3C, 0x3C)
            );
    }

    private void ApplyCurrentTheme()
    {
        if (!OperatingSystem.IsWindows() || _windowHandle == IntPtr.Zero)
        {
            return;
        }

        var palette = ResolvePalette(_theme);
        var immersiveDarkMode = palette.IsDark ? 1 : 0;
        var result = DwmSetWindowAttribute(
            _windowHandle,
            DwmwaUseImmersiveDarkMode,
            ref immersiveDarkMode,
            sizeof(int)
        );
        if (result != 0)
        {
            DwmSetWindowAttribute(
                _windowHandle,
                DwmwaUseImmersiveDarkModeBefore20H1,
                ref immersiveDarkMode,
                sizeof(int)
            );
        }

        var captionColor = palette.CaptionColor;
        var textColor = palette.TextColor;
        var borderColor = palette.BorderColor;
        DwmSetWindowAttribute(_windowHandle, DwmwaCaptionColor, ref captionColor, sizeof(int));
        DwmSetWindowAttribute(_windowHandle, DwmwaTextColor, ref textColor, sizeof(int));
        DwmSetWindowAttribute(_windowHandle, DwmwaBorderColor, ref borderColor, sizeof(int));
    }

    private static int ToColorRef(byte red, byte green, byte blue)
    {
        return red | (green << 8) | (blue << 16);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr windowHandle,
        int attribute,
        ref int value,
        int valueSize
    );
}

internal readonly record struct WindowTitleBarPalette(
    bool IsDark,
    int CaptionColor,
    int TextColor,
    int BorderColor
);
