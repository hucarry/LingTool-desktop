using System.Text.Json;
using System.Text.Json.Nodes;
using ToolHub.App.Models;

namespace ToolHub.App;

public sealed class MessageContext
{
    private readonly Action<object> _sendMessage;

    public MessageContext(
        Action<object> sendMessage,
        Func<string?, string?> browsePython,
        Func<string?, string?, string?, string?> browseFile,
        JsonSerializerOptions jsonOptions)
    {
        _sendMessage = sendMessage;
        BrowsePython = browsePython;
        BrowseFile = browseFile;
        JsonOptions = jsonOptions;
    }

    public Func<string?, string?> BrowsePython { get; }

    public Func<string?, string?, string?, string?> BrowseFile { get; }

    public JsonSerializerOptions JsonOptions { get; }

    internal string? RequestId { get; private init; }

    internal string? Operation { get; private init; }

    public void SendMessage(object payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        if (payload is ErrorMessage error && string.IsNullOrWhiteSpace(error.Operation))
        {
            payload = error.WithOperation(Operation);
        }

        if (string.IsNullOrWhiteSpace(RequestId))
        {
            _sendMessage(payload);
            return;
        }

        var response = JsonSerializer.SerializeToNode(payload, JsonOptions) as JsonObject
            ?? throw new InvalidOperationException("Bridge response must serialize to a JSON object.");
        response["requestId"] = RequestId;
        _sendMessage(response);
    }

    internal MessageContext WithRequest(string? requestId, string operation)
    {
        return new MessageContext(_sendMessage, BrowsePython, BrowseFile, JsonOptions)
        {
            RequestId = string.IsNullOrWhiteSpace(requestId) ? null : requestId.Trim(),
            Operation = operation
        };
    }
}

internal delegate void MessageHandler(MessageContext context, string rawMessage);
