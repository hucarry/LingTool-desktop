using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ToolHub.App.Models;

namespace ToolHub.App;

public sealed class MessageRouter : IMessageRouter
{
    private readonly IReadOnlyDictionary<string, MessageHandler> _handlers;
    private readonly ILogger<MessageRouter> _logger;

    internal MessageRouter(IEnumerable<IMessageRouteRegistrar> registrars, ILogger<MessageRouter>? logger = null)
    {
        _logger = logger ?? NullLogger<MessageRouter>.Instance;
        _handlers = BuildHandlers(registrars);
        _logger.LogInformation("Message router initialized with {HandlerCount} handlers.", _handlers.Count);
    }

    public void Dispatch(MessageContext context, string rawMessage)
    {
        using var scope = BridgeLogging.BeginMessageScope(rawMessage);
        var baseMessage = JsonSerializer.Deserialize<IncomingMessage>(rawMessage, context.JsonOptions);
        if (string.IsNullOrWhiteSpace(baseMessage?.Type))
        {
            _logger.LogWarning(
                "Rejected bridge message without type field. PayloadLength={PayloadLength}",
                rawMessage.Length
            );
            context.SendMessage(new ErrorMessage(
                BridgeErrorMessages.MessageMissingTypeField,
                code: BridgeErrorCodes.InvalidRequest,
                operation: BridgeOperations.Application
            ));
            return;
        }

        if (_handlers.TryGetValue(baseMessage.Type, out var handler))
        {
            _logger.LogDebug("Dispatching bridge message {MessageType}.", baseMessage.Type);
            var routedContext = context.WithRequest(
                baseMessage.RequestId,
                ResolveOperation(baseMessage.Type)
            );

            try
            {
                handler(routedContext, rawMessage);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Bridge message {MessageType} failed.", baseMessage.Type);
                routedContext.SendMessage(new ErrorMessage(
                    AppErrorMessages.FailedToHandleMessage,
                    ex.Message
                ));
            }
            return;
        }

        _logger.LogWarning("Rejected unsupported bridge message type {MessageType}.", baseMessage.Type);
        context.SendMessage(new ErrorMessage(
            BridgeErrorMessages.UnsupportedMessageType(baseMessage.Type),
            code: BridgeErrorCodes.UnsupportedMessage,
            operation: BridgeOperations.Application
        ));
    }

    private static IReadOnlyDictionary<string, MessageHandler> BuildHandlers(IEnumerable<IMessageRouteRegistrar> registrars)
    {
        var handlers = new Dictionary<string, MessageHandler>();

        foreach (var registrar in registrars)
        {
            registrar.Register(handlers);
        }

        return handlers;
    }

    private static string ResolveOperation(string messageType)
    {
        return messageType switch
        {
            BridgeMessageTypes.GetTools
                or BridgeMessageTypes.AddTool
                or BridgeMessageTypes.UpdateTool
                or BridgeMessageTypes.DeleteTools
                or BridgeMessageTypes.OpenUrlTool => BridgeOperations.ToolCatalog,
            BridgeMessageTypes.RunTool
                or BridgeMessageTypes.RunToolInTerminal
                or BridgeMessageTypes.StopRun
                or BridgeMessageTypes.GetRuns => BridgeOperations.ToolExecution,
            BridgeMessageTypes.BrowsePython
                or BridgeMessageTypes.BrowseFile
                or BridgeMessageTypes.GetPythonPackages
                or BridgeMessageTypes.InstallPythonPackage
                or BridgeMessageTypes.UninstallPythonPackage => BridgeOperations.PythonPackages,
            BridgeMessageTypes.GetTerminals
                or BridgeMessageTypes.StartTerminal
                or BridgeMessageTypes.TerminalInput
                or BridgeMessageTypes.TerminalResize
                or BridgeMessageTypes.StopTerminal => BridgeOperations.Terminal,
            BridgeMessageTypes.ExportDiagnosticBundle => BridgeOperations.Diagnostics,
            BridgeMessageTypes.GetAiSettings
                or BridgeMessageTypes.SaveAiSettings
                or BridgeMessageTypes.TestAiConnection
                or BridgeMessageTypes.TestAiModel => BridgeOperations.AiSettings,
            BridgeMessageTypes.SendAiChat => BridgeOperations.AiChat,
            _ => BridgeOperations.Application
        };
    }
}
