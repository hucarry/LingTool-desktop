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
        services.AddSingleton<IToolRegistry>(_ => new ToolRegistry(toolsFilePath, jsonOptions));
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
