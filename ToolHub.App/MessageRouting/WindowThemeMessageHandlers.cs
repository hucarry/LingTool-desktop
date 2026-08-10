using System.Text.Json;
using ToolHub.App.Models;

namespace ToolHub.App;

internal sealed class WindowThemeMessageHandlers(
    WindowThemeService windowThemeService) : IMessageRouteRegistrar
{
    public void Register(IDictionary<string, MessageHandler> handlers)
    {
        handlers[BridgeMessageTypes.SetWindowTheme] = HandleSetWindowTheme;
    }

    private void HandleSetWindowTheme(MessageContext context, string rawMessage)
    {
        var request = JsonSerializer.Deserialize<SetWindowThemeRequest>(
            rawMessage,
            context.JsonOptions
        );
        var theme = request?.Theme?.Trim().ToLowerInvariant();
        if (theme is not ("dark" or "light"))
        {
            context.SendMessage(new ErrorMessage(
                BridgeErrorMessages.InvalidWindowTheme,
                code: BridgeErrorCodes.InvalidRequest
            ));
            return;
        }

        windowThemeService.Apply(theme);
    }
}
