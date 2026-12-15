using System.Text.Json;
using ToolHub.App.Models;

namespace ToolHub.App.Tests;

public class AiToolAssistantTests
{
    private sealed class FakeAi : IAiSettingsService
    {
        public bool Enabled = true;
        public IReadOnlyList<AiChatMessage>? Sent;
        public CancellationToken Token;
        public AiSettingsView GetSettingsView() => new() { IsCloudModelEnabled = Enabled };
        public AiSettingsView SaveSettings(SaveAiSettingsRequest request) => throw new NotSupportedException();
        public Task<AiConnectionTestResult> TestConnectionAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<AiModelTestResult> TestModelAsync(string? model, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SendChatAsync(IReadOnlyList<AiChatMessage> messages, Action<string> onChunk, CancellationToken cancellationToken)
        {
            Sent = messages;
            Token = cancellationToken;
            onChunk("first");
            onChunk(" second");
            return Task.CompletedTask;
        }
    }

    private static JsonElement Input(bool confirmed = true, string kind = "number", string locale = "en-US") =>
        JsonSerializer.SerializeToElement(new {
            confirmed, locale, name = "Demo", type = "node", path = "PRIVATE", logs = "LOG_DATA", goal = "GOAL_DATA",
            fields = new[] { new { name = "limit", kind, required = true, defaultValue = "PRIVATE", options = Array.Empty<string>() } }
        });

    [Theory]
    [InlineData("suggest", "zh-CN")]
    [InlineData("diagnose", "en-US")]
    [InlineData("document", "zh-CN")]
    [InlineData("document", "en-US")]
    [InlineData("explain", "en-US")]
    public async Task SendsOnlySelectedContext(string action, string locale)
    {
        var fake = new FakeAi();
        using var source = new CancellationTokenSource();
        var result = await new ToolAssistantService(fake).HandleAsync(action, Input(locale: locale), source.Token);
        Assert.Equal(source.Token, fake.Token);
        Assert.Equal("first second", JsonSerializer.SerializeToElement(result).GetProperty("text").GetString());
        Assert.Contains(locale == "zh-CN" ? "Chinese" : "English", fake.Sent![0].Content);
        if (action == "document") Assert.Contains("Markdown README", fake.Sent[0].Content);
        var data = fake.Sent[1].Content;
        Assert.DoesNotContain("PRIVATE", data);
        Assert.Equal(action == "diagnose", data.Contains("LOG_DATA"));
        Assert.Equal(action == "suggest", data.Contains("GOAL_DATA"));
    }

    [Fact]
    public async Task RejectsBeforeSending()
    {
        var fake = new FakeAi();
        var assistant = new ToolAssistantService(fake);
        await Assert.ThrowsAsync<ArgumentException>(() => assistant.HandleAsync("explain", Input(false), default));
        await Assert.ThrowsAsync<ArgumentException>(() => assistant.HandleAsync("suggest", Input(kind: "secret"), default));
        await Assert.ThrowsAsync<ArgumentException>(() => assistant.HandleAsync("unknown", Input(), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => assistant.HandleAsync("explain", Input(), new(true)));
        fake.Enabled = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => assistant.HandleAsync("diagnose", Input(), default));
        Assert.Null(fake.Sent);
    }
}
