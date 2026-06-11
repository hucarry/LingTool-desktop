using System.Text.Json;
using ToolHub.App.Models;

namespace ToolHub.App;

internal sealed class AiMessageHandlers(IAiSettingsService aiSettingsService) : IMessageRouteRegistrar
{
    public void Register(IDictionary<string, MessageHandler> handlers)
    {
        handlers[BridgeMessageTypes.GetAiSettings] = (context, _) =>
        {
            context.SendMessage(new AiSettingsMessage(aiSettingsService.GetSettingsView()));
        };
        handlers[BridgeMessageTypes.SaveAiSettings] = HandleSaveAiSettings;
        handlers[BridgeMessageTypes.TestAiConnection] = HandleTestAiConnection;
        handlers[BridgeMessageTypes.TestAiModel] = HandleTestAiModel;
        handlers[BridgeMessageTypes.SendAiChat] = HandleSendAiChat;
    }

    private void HandleSaveAiSettings(MessageContext context, string rawMessage)
    {
        var request = JsonSerializer.Deserialize<SaveAiSettingsRequest>(rawMessage, context.JsonOptions);
        if (request is null)
        {
            context.SendMessage(new ErrorMessage("AI settings payload is invalid."));
            return;
        }

        try
        {
            var settings = aiSettingsService.SaveSettings(request);
            context.SendMessage(new AiSettingsSavedMessage(settings));
        }
        catch (Exception ex)
        {
            context.SendMessage(new ErrorMessage("Failed to save AI settings.", ex.Message));
        }
    }

    private void HandleTestAiConnection(MessageContext context, string rawMessage)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var result = await aiSettingsService.TestConnectionAsync();
                context.SendMessage(new AiConnectionTestedMessage(result));
            }
            catch (Exception ex)
            {
                context.SendMessage(new ErrorMessage("Failed to test AI connection.", ex.Message));
            }
        });
    }

    private void HandleTestAiModel(MessageContext context, string rawMessage)
    {
        var request = JsonSerializer.Deserialize<TestAiModelRequest>(rawMessage, context.JsonOptions);

        _ = Task.Run(async () =>
        {
            try
            {
                var result = await aiSettingsService.TestModelAsync(request?.Model);
                context.SendMessage(new AiModelTestedMessage(result));
            }
            catch (Exception ex)
            {
                context.SendMessage(new ErrorMessage("Failed to test AI model.", ex.Message));
            }
        });
    }

    private void HandleSendAiChat(MessageContext context, string rawMessage)
    {
        var request = JsonSerializer.Deserialize<SendAiChatRequest>(rawMessage, context.JsonOptions);
        if (request is null || string.IsNullOrWhiteSpace(request.RequestId))
        {
            context.SendMessage(new ErrorMessage("AI chat request id is required."));
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await aiSettingsService.SendChatAsync(
                    request.Messages ?? [],
                    chunk => context.SendMessage(new AiChatChunkMessage(request.RequestId, chunk))
                );
                context.SendMessage(new AiChatCompletedMessage(request.RequestId, success: true));
            }
            catch (Exception ex)
            {
                context.SendMessage(new AiChatCompletedMessage(request.RequestId, success: false, ex.Message));
            }
        });
    }
}
