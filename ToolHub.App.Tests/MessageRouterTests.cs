using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using ToolHub.App;
using ToolHub.App.Models;

namespace ToolHub.App.Tests;

public sealed class MessageRouterTests
{
    [Fact]
    public void Dispatch_ShouldUseRegisteredHandler()
    {
        var sent = new List<object>();
        var router = new MessageRouter([new TestRegistrar("ping", static (context, _) =>
        {
            context.SendMessage(new ErrorMessage("pong"));
        })]);
        var context = new MessageContext(
            sent.Add,
            static _ => null,
            static (_, _, _) => null,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        router.Dispatch(context, """{"type":"ping"}""");

        var message = Assert.IsType<ErrorMessage>(sent.Single());
        Assert.Equal("pong", message.Message);
    }

    [Fact]
    public void Dispatch_ShouldReturnMissingTypeError_WhenTypeIsAbsent()
    {
        var sent = new List<object>();
        var router = new MessageRouter([]);
        var context = new MessageContext(
            sent.Add,
            static _ => null,
            static (_, _, _) => null,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        router.Dispatch(context, """{"foo":"bar"}""");

        var error = Assert.IsType<ErrorMessage>(sent.Single());
        Assert.Equal(BridgeErrorMessages.MessageMissingTypeField, error.Message);
    }

    [Fact]
    public void Dispatch_ShouldNotLogRawPayload_WhenTypeIsAbsent()
    {
        var logger = new CapturingLogger<MessageRouter>();
        var router = new MessageRouter([], logger);
        var context = new MessageContext(
            _ => { },
            static _ => null,
            static (_, _, _) => null,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        router.Dispatch(context, """{"apiKey":"super-secret-value"}""");

        Assert.DoesNotContain(logger.Messages, message =>
            message.Contains("super-secret-value", StringComparison.Ordinal));
    }

    [Fact]
    public void Dispatch_ShouldReturnUnsupportedTypeError_WhenHandlerMissing()
    {
        var sent = new List<object>();
        var router = new MessageRouter([]);
        var context = new MessageContext(
            sent.Add,
            static _ => null,
            static (_, _, _) => null,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        router.Dispatch(context, """{"type":"unknown"}""");

        var error = Assert.IsType<ErrorMessage>(sent.Single());
        Assert.Equal(BridgeErrorMessages.UnsupportedMessageType("unknown"), error.Message);
    }

    [Fact]
    public void Dispatch_ShouldCorrelateResponseAndAttachOperationToErrors()
    {
        var sent = new List<object>();
        var router = new MessageRouter([new TestRegistrar(BridgeMessageTypes.AddTool, static (context, _) =>
        {
            context.SendMessage(new ErrorMessage("catalog failed"));
        })]);
        var context = new MessageContext(
            sent.Add,
            static _ => null,
            static (_, _, _) => null,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        router.Dispatch(
            context,
            """{"type":"addTool","requestId":"request-123"}"""
        );

        var response = Assert.IsType<JsonObject>(sent.Single());
        Assert.Equal("request-123", response["requestId"]?.GetValue<string>());
        Assert.Equal(BridgeOperations.ToolCatalog, response["operation"]?.GetValue<string>());
        Assert.Equal(BridgeErrorCodes.OperationFailed, response["code"]?.GetValue<string>());
    }

    private sealed class TestRegistrar(string type, MessageHandler handler) : IMessageRouteRegistrar
    {
        public void Register(IDictionary<string, MessageHandler> handlers)
        {
            handlers[type] = handler;
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }
}
