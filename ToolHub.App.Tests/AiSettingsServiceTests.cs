using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using ToolHub.App;
using ToolHub.App.Models;

namespace ToolHub.App.Tests;

public sealed class AiSettingsServiceTests
{
    private sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(handler(request));
        }
    }

    private sealed class FakeHttpClientFactory(HttpClient httpClient) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => httpClient;
    }

    [Fact]
    public void GetSettingsView_ShouldReturnDefaults_WhenNoSettingsFile()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var settingsFile = Path.Combine(tempDirectory, "ai-settings.json");

        try
        {
            var fakeHandler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
            var fakeClient = new HttpClient(fakeHandler);
            var factory = new FakeHttpClientFactory(fakeClient);

            var service = new AiSettingsService(
                factory,
                new JsonSerializerOptions(JsonSerializerDefaults.Web),
                NullLogger<AiSettingsService>.Instance,
                settingsFile
            );

            var settings = service.GetSettingsView();
            Assert.NotNull(settings);
            Assert.Equal("gpt-3.5-turbo", settings.Model);
            Assert.Contains("https://api.openai.com/v1", settings.SavedApiBases);
        }
        finally
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, true);
            }
        }
    }

    [Fact]
    public void SaveSettings_ShouldPersistSettings()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var settingsFile = Path.Combine(tempDirectory, "ai-settings.json");

        try
        {
            var fakeHandler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
            var fakeClient = new HttpClient(fakeHandler);
            var factory = new FakeHttpClientFactory(fakeClient);

            var service = new AiSettingsService(
                factory,
                new JsonSerializerOptions(JsonSerializerDefaults.Web),
                NullLogger<AiSettingsService>.Instance,
                settingsFile
            );

            var request = new SaveAiSettingsRequest
            {
                IsCloudModelEnabled = true,
                ApiBase = "https://custom-api.com/v1",
                Model = "custom-model",
                SavedApiBases = new List<string> { "https://custom-api.com/v1" }
            };

            var view = service.SaveSettings(request);
            Assert.True(view.IsCloudModelEnabled);
            Assert.Equal("https://custom-api.com/v1", view.ApiBase);
            Assert.Equal("custom-model", view.Model);

            // Read again to verify persistence
            var view2 = service.GetSettingsView();
            Assert.Equal("https://custom-api.com/v1", view2.ApiBase);
            Assert.Equal("custom-model", view2.Model);
        }
        finally
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, true);
            }
        }
    }

    [Fact]
    public void SettingsStore_ShouldRecoverFromBackup_WhenPrimaryFileIsCorrupt()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var settingsFile = Path.Combine(tempDirectory, "ai-settings.json");

        try
        {
            var store = new AiSettingsStore(
                settingsFile,
                new JsonSerializerOptions(JsonSerializerDefaults.Web),
                NullLogger.Instance
            );
            store.SaveSettingsFile(new AiSettingsStore.AiSettingsStorage
            {
                ApiBase = "https://first.example/v1",
                Model = "first-model"
            });
            store.SaveSettingsFile(new AiSettingsStore.AiSettingsStorage
            {
                ApiBase = "https://second.example/v1",
                Model = "second-model"
            });
            File.WriteAllText(settingsFile, "{not-json");

            var recovered = store.ReadSettings();

            Assert.Equal("https://first.example/v1", recovered.ApiBase);
            Assert.Equal("first-model", recovered.Model);
            Assert.Contains("\"schemaVersion\": 1", File.ReadAllText(settingsFile));
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }
}
