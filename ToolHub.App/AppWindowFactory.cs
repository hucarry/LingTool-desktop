using System.Text.Json;
using Microsoft.Extensions.Logging;
using Photino.NET;
using ToolHub.App.Models;

namespace ToolHub.App;

internal static class AppWindowFactory
{
    internal static PhotinoWindow CreateMainWindow(
        IMessageRouter messageRouter,
        JsonSerializerOptions jsonOptions,
        AppShutdownCoordinator shutdownCoordinator,
        IFileDialogService dialogPicker,
        WindowThemeService windowThemeService,
        Action<object> sendMessage,
        ILoggerFactory loggerFactory
    )
    {
        var logger = loggerFactory.CreateLogger(typeof(AppWindowFactory).FullName ?? nameof(AppWindowFactory));
        var iconPath = ResolveWindowIconPath();
        PhotinoWindow? window = null;
        window = new PhotinoWindow().SetTitle("ToolHub Local Tool Platform")
            .SetIconFile(iconPath)
            .SetUseOsDefaultLocation(true)
            .SetSize(1380, 900)
            .Center()
            .RegisterWindowCreatedHandler((sender, _) =>
            {
                if (sender is PhotinoWindow createdWindow)
                {
                    windowThemeService.Attach(createdWindow.WindowHandle);
                    TryApplyWindowIcon(createdWindow);
                }
            })
            .RegisterWindowClosingHandler((_, _) =>
            {
                shutdownCoordinator.Shutdown();
                return false;
            })
            .RegisterWebMessageReceivedHandler((_, rawMessage) =>
            {
                logger.LogDebug("Received bridge message. MessageLength={MessageLength}", rawMessage.Length);
                HandleMessage(
                    rawMessage,
                    messageRouter,
                    jsonOptions,
                    sendMessage,
                    logger,
                    defaultPath => window is null ? null : dialogPicker.ShowPythonPicker(window, defaultPath),
                    (defaultPath, filter, purpose) => window is null ? null : dialogPicker.ShowFilePicker(
                        window,
                        "Select File",
                        defaultPath,
                        filter,
                        purpose
                    )
                );
            });

        return window;
    }

    internal static string ResolveWindowIconPath()
    {
        return Path.Combine(AppContext.BaseDirectory, "Assets", "toolhub.ico");
    }

    internal static void TryApplyWindowIcon(PhotinoWindow window)
    {
        try
        {
            WindowsTaskbarIcon.ApplyWindowIcon(window.WindowHandle, ResolveWindowIconPath());
        }
        catch (ApplicationException)
        {
            // Photino exposes WindowHandle only after the native window is initialized.
        }
    }

    internal static string ResolveFrontendIndexPath(string appRoot)
    {
        var fromOutputFolder = Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html");
        if (File.Exists(fromOutputFolder))
        {
            return fromOutputFolder;
        }

        var fromProjectFolder = Path.Combine(appRoot, "ToolHub.App", "wwwroot", "index.html");
        if (File.Exists(fromProjectFolder))
        {
            return fromProjectFolder;
        }

        return fromProjectFolder;
    }

    private static void HandleMessage(
        string rawMessage,
        IMessageRouter messageRouter,
        JsonSerializerOptions jsonOptions,
        Action<object> sendMessage,
        ILogger logger,
        Func<string?, string?> browsePython,
        Func<string?, string?, string?, string?> browseFile
    )
    {
        try
        {
            var context = new MessageContext(
                sendMessage,
                browsePython,
                browseFile,
                jsonOptions
            );

            messageRouter.Dispatch(context, rawMessage);
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Failed to handle bridge message. PayloadLength={PayloadLength}",
                rawMessage.Length
            );
            sendMessage(new ErrorMessage(AppErrorMessages.FailedToHandleMessage, ex.Message));
        }
    }
}
