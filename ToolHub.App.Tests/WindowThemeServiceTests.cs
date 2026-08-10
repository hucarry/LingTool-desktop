using System.Text.Json;
using ToolHub.App.Models;

namespace ToolHub.App.Tests;

public sealed class WindowThemeServiceTests
{
    [Fact]
    public void ResolvePalette_ShouldMatchFrontendThemeColors()
    {
        var dark = WindowThemeService.ResolvePalette("dark");
        var light = WindowThemeService.ResolvePalette("light");

        Assert.True(dark.IsDark);
        Assert.Equal(0x00262525, dark.CaptionColor);
        Assert.Equal(0x00CCCCCC, dark.TextColor);
        Assert.Equal(0x003C3C3C, dark.BorderColor);

        Assert.False(light.IsDark);
        Assert.Equal(0x00FBF6F3, light.CaptionColor);
        Assert.Equal(0x0037291F, light.TextColor);
        Assert.Equal(0x00E8DCD5, light.BorderColor);
    }

    [Fact]
    public void MessageHandler_ShouldRejectUnsupportedTheme()
    {
        var sent = new List<object>();
        var router = new MessageRouter([
            new WindowThemeMessageHandlers(new WindowThemeService())
        ]);
        var context = new MessageContext(
            sent.Add,
            static _ => null,
            static (_, _, _) => null,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        router.Dispatch(context, """{"type":"setWindowTheme","theme":"contrast"}""");

        var error = Assert.IsType<ErrorMessage>(Assert.Single(sent));
        Assert.Equal(BridgeErrorCodes.InvalidRequest, error.Code);
        Assert.Equal(BridgeOperations.Application, error.Operation);
    }
}
