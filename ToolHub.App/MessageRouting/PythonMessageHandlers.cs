using System.Text.Json;
using ToolHub.App.Models;

namespace ToolHub.App;

internal sealed class PythonMessageHandlers(
    IPythonPackageService pythonPackageService,
    BackgroundTaskSupervisor backgroundTasks) : IMessageRouteRegistrar
{
    public void Register(IDictionary<string, MessageHandler> handlers)
    {
        handlers[BridgeMessageTypes.BrowsePython] = HandleBrowsePython;
        handlers[BridgeMessageTypes.BrowseFile] = HandleBrowseFile;
        handlers[BridgeMessageTypes.GetPythonPackages] = HandleGetPythonPackages;
        handlers[BridgeMessageTypes.InstallPythonPackage] = HandleInstallPythonPackage;
        handlers[BridgeMessageTypes.UninstallPythonPackage] = HandleUninstallPythonPackage;
    }

    private static void HandleBrowsePython(MessageContext context, string rawMessage)
    {
        var request = JsonSerializer.Deserialize<BrowsePythonRequest>(rawMessage, context.JsonOptions);
        var selectedPath = context.BrowsePython(request?.DefaultPath);
        context.SendMessage(new PythonSelectedMessage(selectedPath, request?.Purpose));
    }

    private static void HandleBrowseFile(MessageContext context, string rawMessage)
    {
        var request = JsonSerializer.Deserialize<BrowseFileRequest>(rawMessage, context.JsonOptions);
        var selectedPath = context.BrowseFile(request?.DefaultPath, request?.Filter, request?.Purpose);
        context.SendMessage(new FileSelectedMessage(selectedPath, request?.Purpose));
    }

    private void HandleGetPythonPackages(MessageContext context, string rawMessage)
    {
        var request = JsonSerializer.Deserialize<GetPythonPackagesRequest>(rawMessage, context.JsonOptions);
        backgroundTasks.TryRun(
            "python-package-list",
            async cancellationToken =>
            {
                var result = await pythonPackageService.GetInstalledPackagesAsync(
                    request?.PythonPath,
                    cancellationToken
                );
                context.SendMessage(new PythonPackagesMessage(result.PythonPath, result.Packages));
            },
            ex => context.SendMessage(new ErrorMessage(
                PythonErrorMessages.FailedToReadInstalledPythonPackages,
                ex.Message
            ))
        );
    }

    private void HandleInstallPythonPackage(MessageContext context, string rawMessage)
    {
        var request = JsonSerializer.Deserialize<InstallPythonPackageRequest>(rawMessage, context.JsonOptions);
        if (request is null || string.IsNullOrWhiteSpace(request.PackageName))
        {
            context.SendMessage(new ErrorMessage(
                BridgeErrorMessages.InstallPythonPackageMissingPackageName,
                code: BridgeErrorCodes.InvalidRequest
            ));
            return;
        }

        backgroundTasks.TryRun(
            "python-package-install",
            async cancellationToken =>
            {
                var pythonForStatus = request.PythonPath ?? "python";

                context.SendMessage(new PythonPackageInstallStatusMessage(
                    request.PackageName,
                    PythonPackageActions.Install,
                    PythonPackageInstallStates.Running,
                    pythonForStatus
                ));

                var result = await pythonPackageService.InstallPackageAsync(
                    request.PythonPath,
                    request.PackageName,
                    cancellationToken
                );

                context.SendMessage(new PythonPackageInstallStatusMessage(
                    result.PackageName,
                    PythonPackageActions.Install,
                    result.Success ? PythonPackageInstallStates.Succeeded : PythonPackageInstallStates.Failed,
                    result.PythonPath,
                    result.Message
                ));

                if (result.Success)
                {
                    var packageResult = await pythonPackageService.GetInstalledPackagesAsync(
                        result.PythonPath,
                        cancellationToken
                    );
                    context.SendMessage(new PythonPackagesMessage(packageResult.PythonPath, packageResult.Packages));
                }
            },
            ex =>
            {
                var pythonForStatus = request.PythonPath ?? "python";
                context.SendMessage(new PythonPackageInstallStatusMessage(
                    request.PackageName,
                    PythonPackageActions.Install,
                    PythonPackageInstallStates.Failed,
                    pythonForStatus,
                    ex.Message
                ));
            }
        );
    }

    private void HandleUninstallPythonPackage(MessageContext context, string rawMessage)
    {
        var request = JsonSerializer.Deserialize<UninstallPythonPackageRequest>(rawMessage, context.JsonOptions);
        if (request is null || string.IsNullOrWhiteSpace(request.PackageName))
        {
            context.SendMessage(new ErrorMessage(
                BridgeErrorMessages.UninstallPythonPackageMissingPackageName,
                code: BridgeErrorCodes.InvalidRequest
            ));
            return;
        }

        backgroundTasks.TryRun(
            "python-package-uninstall",
            async cancellationToken =>
            {
                var pythonForStatus = request.PythonPath ?? "python";

                context.SendMessage(new PythonPackageInstallStatusMessage(
                    request.PackageName,
                    PythonPackageActions.Uninstall,
                    PythonPackageInstallStates.Running,
                    pythonForStatus
                ));

                var result = await pythonPackageService.UninstallPackageAsync(
                    request.PythonPath,
                    request.PackageName,
                    cancellationToken
                );

                context.SendMessage(new PythonPackageInstallStatusMessage(
                    result.PackageName,
                    PythonPackageActions.Uninstall,
                    result.Success ? PythonPackageInstallStates.Succeeded : PythonPackageInstallStates.Failed,
                    result.PythonPath,
                    result.Message
                ));

                if (result.Success)
                {
                    var packageResult = await pythonPackageService.GetInstalledPackagesAsync(
                        result.PythonPath,
                        cancellationToken
                    );
                    context.SendMessage(new PythonPackagesMessage(packageResult.PythonPath, packageResult.Packages));
                }
            },
            ex =>
            {
                var pythonForStatus = request.PythonPath ?? "python";
                context.SendMessage(new PythonPackageInstallStatusMessage(
                    request.PackageName,
                    PythonPackageActions.Uninstall,
                    PythonPackageInstallStates.Failed,
                    pythonForStatus,
                    ex.Message
                ));
            }
        );
    }
}
