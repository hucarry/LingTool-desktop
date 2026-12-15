using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using ToolHub.App.Configuration;

namespace ToolHub.App;

internal static class AppServiceRegistration
{
    internal static ServiceProvider BuildServiceProvider(
        string appRoot,
        string toolsFilePath,
        JsonSerializerOptions jsonOptions,
        Action<object> sendMessage
    )
    {
        var services = new ServiceCollection();

        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddSerilog(Log.Logger, dispose: false);
        });
        services.AddSingleton(jsonOptions);
        services.AddSingleton(sendMessage);
        services.AddSingleton(_ => new ToolRegistry(toolsFilePath, jsonOptions));
        services.AddSingleton<IToolRegistry>(p => p.GetRequiredService<ToolRegistry>());
        services.AddHttpClient("PluginRepository")
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddHttpClient("AiClient", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(45);
        });
        services.AddSingleton<IDiagnosticBundleService>(provider =>
            new DiagnosticBundleService(
                appRoot,
                toolsFilePath,
                provider.GetRequiredService<ILogger<DiagnosticBundleService>>()
            )
        );
        services.AddSingleton<IPythonPackageService>(provider =>
            new PythonPackageManager(appRoot, provider.GetRequiredService<ILogger<PythonPackageManager>>())
        );
        services.AddSingleton<IAiSettingsService, AiSettingsService>();
        services.AddSingleton<IFileDialogService>(_ => new AppDialogPicker(appRoot));
        services.AddSingleton(_ => new RunHistoryStore(Path.ChangeExtension(toolsFilePath, ".db")));
        services.AddSingleton<IProcessManager>(provider =>
            new ProcessManager(
                provider.GetRequiredService<Action<object>>(),
                new ProcessManagerOptions(),
                provider.GetRequiredService<RunHistoryStore>(),
                provider.GetRequiredService<ILogger<ProcessManager>>()
            )
        );
        services.AddSingleton<ITerminalManager>(provider =>
            new TerminalManager(
                provider.GetRequiredService<Action<object>>(),
                provider.GetRequiredService<ILogger<TerminalManager>>()
            )
        );
        services.AddSingleton<BackgroundTaskSupervisor>();
        var platformRoot = Path.Combine(appRoot, ".toolhub");
        services.AddSingleton(p => new PluginService(platformRoot, p.GetRequiredService<IToolRegistry>(), jsonOptions));
        services.AddSingleton(p => new PluginRepositoryService(platformRoot, p.GetRequiredService<PluginService>(),
            p.GetRequiredService<IHttpClientFactory>()));
        services.AddSingleton(_ => new PluginStudioService(platformRoot));
        services.AddSingleton(p => new PluginEnvironmentService(platformRoot, p.GetRequiredService<PluginService>().GetRuntimeRoot));
        services.AddSingleton(p => new WorkflowService(platformRoot, p.GetRequiredService<IToolRegistry>(),
            p.GetRequiredService<PluginEnvironmentService>().ResolveForRun));
        services.AddSingleton(p => new CatalogSnapshots(platformRoot, p.GetRequiredService<ToolRegistry>()));
        services.AddSingleton<ToolAssistantService>();
        services.AddSingleton<IMessageRouteRegistrar>(p => new PlatformMessageHandlers(
            p.GetRequiredService<BackgroundTaskSupervisor>(), new Dictionary<string, PlatformAction>
            {
                ["catalog"] = (action, input, token) => p.GetRequiredService<CatalogSnapshots>().HandleAsync(action, input, token),
                ["repository"] = (action, input, token) => p.GetRequiredService<PluginRepositoryService>().HandleAsync(action, input, token),
                ["studio"] = (action, input, token) => p.GetRequiredService<PluginStudioService>().HandleAsync(action, input, token),
                ["plugins"] = (action, input, _) => Task.FromResult(p.GetRequiredService<PluginService>().Handle(action, input)),
                ["runtimes"] = (action, input, token) => p.GetRequiredService<PluginEnvironmentService>().HandleAsync(action, input, token),
                ["workflows"] = (action, input, token) => p.GetRequiredService<WorkflowService>().HandleAsync(action, input, token),
                ["ai"] = (action, input, token) => p.GetRequiredService<ToolAssistantService>().HandleAsync(action, input, token)
            }));
        services.AddSingleton<ToolExecutionSupport>();
        services.AddSingleton<WindowThemeService>();
        services.AddSingleton<IMessageRouteRegistrar, AppMessageHandlers>();
        services.AddSingleton<IMessageRouteRegistrar, WindowThemeMessageHandlers>();
        services.AddSingleton<IMessageRouteRegistrar, ToolCatalogMessageHandlers>();
        services.AddSingleton<IMessageRouteRegistrar, ToolExecutionMessageHandlers>();
        services.AddSingleton<IMessageRouteRegistrar, PythonMessageHandlers>();
        services.AddSingleton<IMessageRouteRegistrar, TerminalMessageHandlers>();
        services.AddSingleton<IMessageRouteRegistrar, AiMessageHandlers>();
        services.AddSingleton<IMessageRouter>(provider =>
            new MessageRouter(
                provider.GetServices<IMessageRouteRegistrar>(),
                provider.GetRequiredService<ILogger<MessageRouter>>()
            )
        );
        services.AddSingleton<AppShutdownCoordinator>();

        return services.BuildServiceProvider();
    }
}
