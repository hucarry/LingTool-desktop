using System.Text.Json;
using ToolHub.App.Models;

namespace ToolHub.App;

internal sealed class AiMessageHandlers(
    IAiSettingsService aiSettingsService,
    BackgroundTaskSupervisor backgroundTasks) : IMessageRouteRegistrar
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
            context.SendMessage(new ErrorMessage(
                "AI settings payload is invalid.",
                code: BridgeErrorCodes.InvalidRequest
            ));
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
        backgroundTasks.TryRun(
            "ai-connection-test",
            async cancellationToken =>
            {
                var result = await aiSettingsService.TestConnectionAsync(cancellationToken);
                context.SendMessage(new AiConnectionTestedMessage(result));
            },
            ex => context.SendMessage(new ErrorMessage("Failed to test AI connection.", ex.Message))
        );
    }

    private void HandleTestAiModel(MessageContext context, string rawMessage)
    {
        var request = JsonSerializer.Deserialize<TestAiModelRequest>(rawMessage, context.JsonOptions);

        backgroundTasks.TryRun(
            "ai-model-test",
            async cancellationToken =>
            {
                var result = await aiSettingsService.TestModelAsync(request?.Model, cancellationToken);
                context.SendMessage(new AiModelTestedMessage(result));
            },
            ex => context.SendMessage(new ErrorMessage("Failed to test AI model.", ex.Message))
        );
    }

    private void HandleSendAiChat(MessageContext context, string rawMessage)
    {
        var request = JsonSerializer.Deserialize<SendAiChatRequest>(rawMessage, context.JsonOptions);
        if (request is null || string.IsNullOrWhiteSpace(request.RequestId))
        {
            context.SendMessage(new ErrorMessage(
                "AI chat request id is required.",
                code: BridgeErrorCodes.InvalidRequest
            ));
            return;
        }

        backgroundTasks.TryRun(
            "ai-chat",
            async cancellationToken =>
            {
                await aiSettingsService.SendChatAsync(
                    request.Messages ?? [],
                    chunk => context.SendMessage(new AiChatChunkMessage(request.RequestId, chunk)),
                    cancellationToken
                );
                context.SendMessage(new AiChatCompletedMessage(request.RequestId, success: true));
            },
            ex => context.SendMessage(new AiChatCompletedMessage(
                request.RequestId,
                success: false,
                ex.Message
            ))
        );
    }
}
