using ToolHub.App.Models;
using ToolHub.App.Utils;

namespace ToolHub.App;

internal sealed class AppMessageHandlers(
    IToolRegistry registry,
    IDiagnosticBundleService diagnosticBundleService,
    BackgroundTaskSupervisor backgroundTasks) : IMessageRouteRegistrar
{
    public void Register(IDictionary<string, MessageHandler> handlers)
    {
        handlers[BridgeMessageTypes.GetTools] = (context, _) =>
        {
            context.SendMessage(new ToolsMessage(registry.GetTools()));
        };

        handlers[BridgeMessageTypes.GetAppDefaults] = (context, _) =>
        {
            var appRootPath = PathUtils.ResolveProjectRoot();
            var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

            context.SendMessage(new AppDefaultsMessage(
                PythonInterpreterProbe.ResolveBundled(),
                appRootPath,
                string.IsNullOrWhiteSpace(desktopPath) ? null : desktopPath
            ));
        };
        handlers[BridgeMessageTypes.ExportDiagnosticBundle] = HandleExportDiagnosticBundle;
    }

    private void HandleExportDiagnosticBundle(MessageContext context, string rawMessage)
    {
        var request = System.Text.Json.JsonSerializer.Deserialize<ExportDiagnosticBundleRequest>(rawMessage, context.JsonOptions);

        backgroundTasks.TryRun(
            "diagnostic-export",
            cancellationToken => Task.Run(() =>
            {
                var result = diagnosticBundleService.Export(
                    request?.OutputDirectory,
                    cancellationToken
                );
                context.SendMessage(new DiagnosticBundleExportedMessage(
                    result.BundlePath,
                    result.EntryCount,
                    result.ExportedAt
                ));
            }, cancellationToken),
            ex => context.SendMessage(new ErrorMessage(
                AppErrorMessages.FailedToExportDiagnosticBundle,
                ex.Message
            ))
        );
    }
}
