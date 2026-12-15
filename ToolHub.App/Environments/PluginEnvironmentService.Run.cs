using System.Text.Json;
using ToolHub.App.Utils;

namespace ToolHub.App;

public sealed partial class PluginEnvironmentService
{
    private sealed record Inspection(Active? Active, bool Exists, bool Ready, bool Missing, bool Changed,
        string? Python, string? Issue)
    {
        public bool CanRepair => Issue is "broken" or "required" or "changed";
    }

    private static Active? ReadForRepair(Plugin plugin)
    {
        try { return plugin.Read(); }
        catch (JsonException) { return null; }
    }

    private static Inspection Inspect(Plugin plugin, bool forRun = false)
    {
        var active = ReadForRepair(plugin);
        // A corrupt pointer or a lost pointer with generations left behind is not a fresh install.
        var exists = active != null || File.Exists(plugin.Pointer) || (Directory.Exists(plugin.Home) &&
            Directory.EnumerateDirectories(plugin.Home).Any(dir => Guid.TryParseExact(Path.GetFileName(dir), "N", out _)));
        var ready = active != null && plugin.Ready(active) && PythonInterpreterProbe.IsUsable(plugin.Python(active.Generation));
        var missing = plugin.Requirements != null && !File.Exists(plugin.Requirements);
        var changed = !missing && active != null && active.Hash != plugin.Hash();
        string? python = null, issue = null;
        switch (plugin.Mode)
        {
            case "shared": break;
            case "custom":
            case "auto" when !exists && plugin.PythonPath.Length > 0:
                python = plugin.PythonPath;
                // Merely opening the settings page must not execute a manifest-supplied program.
                if (!Path.IsPathFullyQualified(python) || !File.Exists(python) ||
                    (forRun && !PythonInterpreterProbe.IsUsable(python)))
                    issue = "custom";
                break;
            case "auto" when !exists && !missing: break;
            case "auto":
            case "isolated":
                if (missing) issue = "missing";
                else if (!exists) issue = "required";
                else if (!ready) issue = "broken";
                else if (changed) issue = "changed";
                else python = plugin.Python(active!.Generation);
                break;
            default: issue = "policy"; break;
        }
        return new(active, exists, ready, missing, changed, python, issue);
    }

    public string? ResolveForRun(string id)
    {
        // Ordinary Python tools are not registered as plugins.
        if (getPluginRoot(id) is not { } path) return null;
        Inspection check;
        try
        {
            var plugin = Load(id, path);
            if (plugin.Mode == "shared") return null;
            var job = jobs.GetOrAdd(id, _ => new());
            lock (job.Gate)
            {
                if (job.Source != null)
                    throw new InvalidOperationException("环境任务进行中，请稍后重试 / Environment task in progress, retry later");
                check = Inspect(plugin, forRun: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            throw new InvalidOperationException("无法检查 Python 环境，请修复插件配置 / Cannot check Python environment, repair plugin settings", e);
        }
        if (check.Issue == null) return check.Python;
        throw new InvalidOperationException(check.Issue switch
        {
            "custom" => "自定义 Python 不可用，请修复 runtime.pythonPath / Fix runtime.pythonPath to point to a usable Python interpreter",
            "policy" => "请修复 runtime.environment / Invalid runtime.environment",
            "missing" => "依赖文件缺失，请修复插件 / Missing requirements file, repair the plugin",
            "changed" => "依赖已变化，请在插件环境中修复环境 / Dependencies changed, repair the environment in Plugin environments",
            _ => "独立 Python 环境不可用，请在插件环境中修复环境 / Isolated Python unavailable, repair the environment in Plugin environments"
        });
    }
}
