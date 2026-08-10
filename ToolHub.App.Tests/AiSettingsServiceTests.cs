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
            Assert.Contains("\"schemaVersion\": 2", File.ReadAllText(settingsFile));
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void SettingsStore_ShouldMigrateV1SettingsToProviderSchema()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var settingsFile = Path.Combine(tempDirectory, "ai-settings.json");

        try
        {
            var protectedKey = AiSettingsStore.ProtectSecret("legacy-secret");
            File.WriteAllText(settingsFile, $$"""
                {
                  "schemaVersion": 1,
                  "isCloudModelEnabled": true,
                  "apiBase": "https://legacy.example/v1",
                  "protectedApiKey": "{{protectedKey}}",
                  "model": "legacy-model",
                  "savedApiBases": ["https://legacy.example/v1"]
                }
                """);
            var store = new AiSettingsStore(
                settingsFile,
                new JsonSerializerOptions(JsonSerializerDefaults.Web),
                NullLogger.Instance
            );

            var migrated = store.ReadSettings();

            Assert.Equal(2, migrated.SchemaVersion);
            Assert.Equal(AiSettingsStore.DefaultProviderId, migrated.ActiveProviderId);
            Assert.Equal(AiSettingsStore.DefaultKeyId, migrated.ActiveKeyId);
            var provider = Assert.Single(migrated.Providers);
            Assert.Equal("https://legacy.example/v1", provider.ApiBase);
            Assert.Contains("legacy-model", provider.Models);
            Assert.Equal(protectedKey, Assert.Single(provider.ApiKeys).ProtectedApiKey);
            Assert.Contains("\"schemaVersion\": 2", File.ReadAllText(settingsFile));
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void SaveSettings_ShouldPreserveNullKeyById_AndDeleteOmittedKeys()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var settingsFile = Path.Combine(tempDirectory, "ai-settings.json");

        try
        {
            var service = CreateService(settingsFile, _ => new HttpResponseMessage(HttpStatusCode.OK));
            service.SaveSettings(new SaveAiSettingsRequest
            {
                ActiveProviderId = "openai",
                ActiveKeyId = "primary",
                Model = "gpt-test",
                Providers =
                [
                    new AiProviderInput
                    {
                        Id = "openai",
                        Name = "OpenAI",
                        ApiBase = "https://api.example/v1",
                        Models = ["gpt-test"],
                        ApiKeys =
                        [
                            new AiApiKeyInput { Id = "primary", Name = "Primary", ApiKey = "secret-one" },
                            new AiApiKeyInput { Id = "secondary", Name = "Secondary", ApiKey = "secret-two" }
                        ]
                    }
                ]
            });

            var view = service.SaveSettings(new SaveAiSettingsRequest
            {
                ActiveProviderId = "openai",
                ActiveKeyId = "primary",
                Model = "gpt-test",
                Providers =
                [
                    new AiProviderInput
                    {
                        Id = "openai",
                        Name = "OpenAI",
                        ApiBase = "https://api.example/v1",
                        Models = ["gpt-test"],
                        ApiKeys = [new AiApiKeyInput { Id = "primary", Name = "Renamed", ApiKey = null }]
                    }
                ]
            });

            var provider = Assert.Single(view.Providers);
            var key = Assert.Single(provider.ApiKeys);
            Assert.Equal("primary", key.Id);
            Assert.Equal("Renamed", key.Name);
            Assert.True(key.HasValue);
            Assert.EndsWith("-one", key.MaskedValue, StringComparison.Ordinal);
            var json = File.ReadAllText(settingsFile);
            Assert.DoesNotContain("secret-one", json, StringComparison.Ordinal);
            Assert.DoesNotContain("secondary", json, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task TestConnection_ShouldUseActiveProviderAndKey()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var settingsFile = Path.Combine(tempDirectory, "ai-settings.json");
        Uri? requestedUri = null;
        string? bearerToken = null;

        try
        {
            var service = CreateService(settingsFile, request =>
            {
                requestedUri = request.RequestUri;
                bearerToken = request.Headers.Authorization?.Parameter;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"data\":[{\"id\":\"active-model\"}]}")
                };
            });
            service.SaveSettings(new SaveAiSettingsRequest
            {
                ActiveProviderId = "active",
                ActiveKeyId = "active-key",
                Providers =
                [
                    new AiProviderInput { Id = "inactive", ApiBase = "https://inactive.example/v1" },
                    new AiProviderInput
                    {
                        Id = "active",
                        ApiBase = "https://active.example/v1",
                        ApiKeys = [new AiApiKeyInput { Id = "active-key", ApiKey = "active-secret" }]
                    }
                ]
            });

            var result = await service.TestConnectionAsync();

            Assert.True(result.Success);
            Assert.Equal("https://active.example/v1/models", requestedUri?.ToString());
            Assert.Equal("active-secret", bearerToken);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void SaveSettings_ShouldClearStoredKeys_WhenProviderAuthorityChanges()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var settingsFile = Path.Combine(tempDirectory, "ai-settings.json");

        try
        {
            var service = CreateService(settingsFile, _ => new HttpResponseMessage(HttpStatusCode.OK));
            service.SaveSettings(new SaveAiSettingsRequest
            {
                ActiveProviderId = "provider",
                ActiveKeyId = "key",
                Providers =
                [
                    new AiProviderInput
                    {
                        Id = "provider",
                        ApiBase = "https://first.example/v1",
                        ApiKeys = [new AiApiKeyInput { Id = "key", ApiKey = "must-not-move" }]
                    }
                ]
            });

            var view = service.SaveSettings(new SaveAiSettingsRequest
            {
                ActiveProviderId = "provider",
                ActiveKeyId = "key",
                Providers =
                [
                    new AiProviderInput
                    {
                        Id = "provider",
                        ApiBase = "https://second.example/v1",
                        ApiKeys = [new AiApiKeyInput { Id = "key", ApiKey = null }]
                    }
                ]
            });

            Assert.False(Assert.Single(Assert.Single(view.Providers).ApiKeys).HasValue);
            Assert.DoesNotContain("must-not-move", File.ReadAllText(settingsFile), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task TestConnection_ShouldRejectRemoteHttpBeforeSendingRequest()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var settingsFile = Path.Combine(tempDirectory, "ai-settings.json");
        var requestCount = 0;

        try
        {
            var service = CreateService(settingsFile, _ =>
            {
                requestCount += 1;
                return new HttpResponseMessage(HttpStatusCode.OK);
            });
            service.SaveSettings(new SaveAiSettingsRequest
            {
                ActiveProviderId = "provider",
                ActiveKeyId = "key",
                Providers =
                [
                    new AiProviderInput
                    {
                        Id = "provider",
                        ApiBase = "http://remote.example/v1",
                        ApiKeys = [new AiApiKeyInput { Id = "key", ApiKey = "secret" }]
                    }
                ]
            });

            var result = await service.TestConnectionAsync();

            Assert.False(result.Success);
            Assert.Contains("HTTPS", result.Message, StringComparison.Ordinal);
            Assert.Equal(0, requestCount);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void SettingsStore_ShouldNotOverwriteUnsupportedFutureSchema()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var settingsFile = Path.Combine(tempDirectory, "ai-settings.json");

        try
        {
            File.WriteAllText($"{settingsFile}.bak", "{\"schemaVersion\":2}");
            File.WriteAllText(settingsFile, "{\"schemaVersion\":99}");
            var store = new AiSettingsStore(
                settingsFile,
                new JsonSerializerOptions(JsonSerializerDefaults.Web),
                NullLogger.Instance
            );

            var error = Assert.ThrowsAny<Exception>(store.ReadSettings);

            Assert.Contains("newer than supported", error.Message, StringComparison.Ordinal);
            Assert.Contains("\"schemaVersion\":99", File.ReadAllText(settingsFile), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static AiSettingsService CreateService(
        string settingsFile,
        Func<HttpRequestMessage, HttpResponseMessage> handler)
    {
        var fakeClient = new HttpClient(new FakeHttpMessageHandler(handler));
        return new AiSettingsService(
            new FakeHttpClientFactory(fakeClient),
            new JsonSerializerOptions(JsonSerializerDefaults.Web),
            NullLogger<AiSettingsService>.Instance,
            settingsFile
        );
    }
}
