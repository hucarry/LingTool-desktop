using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ToolHub.App;

public sealed partial class PluginEnvironmentService(string root, Func<string, string?> getPluginRoot)
{
    private readonly string storage = Path.Combine(Path.GetFullPath(root), "environments");
    private readonly ConcurrentDictionary<string, Job> jobs = new();
    private sealed record Active(Guid Generation, string BasePython, string Version, string? Hash);
    private sealed record Plugin(string Root, string Home, string? Requirements, string Mode, string PythonPath)
    {
        public string Pointer => Path.Combine(Home, "active.json");
        public string Folder(Guid generation) => Path.Combine(Home, generation.ToString("N"));
        public string Python(Guid generation) => Path.Combine(Folder(generation), OperatingSystem.IsWindows() ? "Scripts/python.exe" : "bin/python");
        public Active? Read()
        {
            // An open status snapshot must not prevent atomic replacement or removal on Windows.
            try
            {
                using var stream = new FileStream(Pointer, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return JsonSerializer.Deserialize<Active>(stream);
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }
        public void Save(Active value)
        {
            File.WriteAllText(Pointer + ".tmp", JsonSerializer.Serialize(value));
            File.Move(Pointer + ".tmp", Pointer, true);
        }
        public string? Hash()
        {
            if (Requirements is null) return null;
            using var stream = File.OpenRead(Requirements);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        public bool Ready(Active a) => File.Exists(Python(a.Generation)) && File.Exists(a.BasePython) &&
            File.Exists(Path.Combine(Folder(a.Generation), "pyvenv.cfg"));
    }

    private sealed class Job
    {
        public readonly System.Threading.Lock Gate = new();
        public CancellationTokenSource? Source;
        public bool Listing;
        public string Action = "", State = "idle", Error = "";
        public int Progress;
        public readonly Queue<string> Lines = new();
        public void Log(string line)
        {
            lock (Gate)
            {
                if (Lines.Count >= 120) Lines.Dequeue();
                Lines.Enqueue(line[..Math.Min(line.Length, 800)]);
            }
        }
    }

    private static string Field(JsonElement obj, string name) => obj.ValueKind == JsonValueKind.Object &&
        (obj.TryGetProperty(name, out var v) || obj.TryGetProperty(char.ToUpperInvariant(name[0]) + name[1..], out v)) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";

    private static void CheckDirectory(string dir)
    {
        if (Directory.Exists(dir) && File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("不允许目录链接 / Linked directory rejected");
    }

    private Plugin Load(string id, string? path)
    {
        if (string.IsNullOrWhiteSpace(id) || path is null || !Path.IsPathFullyQualified(path))
            throw new ArgumentException("插件不存在 / Plugin not found");
        var manifest = Path.Combine(path, "plugin.json");
        if (!File.Exists(manifest)) manifest = Path.Combine(path, "manifest.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
        var runtime = doc.RootElement.EnumerateObject().First(x => x.NameEquals("runtime") || x.NameEquals("Runtime")).Value;
        if (!Field(runtime, "type").Equals("python", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("仅支持 Python / Python plugins only");
        var dep = Field(runtime, "dependencies");
        string? requirements = null;
        if (dep.Length > 0)
        {
            var parts = dep.Split('/', '\\');
            if (Path.IsPathRooted(dep) || dep.Contains(':') || parts.Any(s => s.Trim() == ".."))
                throw new ArgumentException("依赖路径无效 / Invalid dependency path");
            requirements = path;
            foreach (var part in parts)
            {
                requirements = Path.Combine(requirements, part);
                if (File.Exists(requirements) || Directory.Exists(requirements))
                    if (File.GetAttributes(requirements).HasFlag(FileAttributes.ReparsePoint))
                        throw new ArgumentException("依赖路径不可为链接 / Linked dependency rejected");
            }
        }
        var home = Path.Combine(storage, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..32]);
        CheckDirectory(storage);
        CheckDirectory(home);
        var mode = Field(runtime, "environment").ToLowerInvariant();
        return new(path, home, requirements, mode == "" ? "auto" : mode, Field(runtime, "pythonPath"));
    }

    public string? ResolvePython(string id)
    {
        try
        {
            var plugin = Load(id, string.IsNullOrWhiteSpace(id) ? null : getPluginRoot(id));
            return plugin.Read() is { } a && plugin.Ready(a) ? plugin.Python(a.Generation) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or JsonException or InvalidOperationException or KeyNotFoundException) { return null; }
    }

    private static object Snapshot(Plugin plugin, Job job)
    {
        var check = Inspect(plugin);
        var a = check.Active;
        return new {
            environment = plugin.Mode, issue = check.Issue, canRepair = check.CanRepair,
            exists = check.Exists, ready = check.Ready, python = a == null ? null : plugin.Python(a.Generation),
            basePython = File.Exists(a?.BasePython) ? a.BasePython : null, version = a?.Version,
            missing = check.Missing, changed = check.Changed,
            action = job.Action, state = job.State, progress = job.Progress, error = job.Error, logs = job.Lines.ToArray()
        };
    }

    public async Task<object> HandleAsync(string action, JsonElement input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (action == "interpreters") return EnvironmentProcess.Interpreters().Distinct().ToArray();
        var id = Field(input, "id");
        var plugin = Load(id, string.IsNullOrWhiteSpace(id) ? null : getPluginRoot(id));
        var job = jobs.GetOrAdd(id, _ => new());
        var python = Field(input, "python");
        var package = Field(input, "package");
        lock (job.Gate)
        {
            if (action == "cancel") _ = job.Source?.CancelAsync();
            if (action is "status" or "cancel") return Snapshot(plugin, job);
            if (job.Source != null || job.Listing) throw new InvalidOperationException("任务进行中 / Task already running");
            if (action != "packages")
            {
                if (action is not ("create" or "rebuild" or "repair" or "delete" or "install" or "check" or "add" or "upgrade" or "uninstall"))
                    throw new ArgumentException("未知操作 / Unknown action");
                if (action is "add" or "upgrade" or "uninstall")
                {
                    var pattern = action == "add" ? @"^[a-zA-Z0-9][a-zA-Z0-9._-]*(==[a-zA-Z0-9.+_-]+)?$" : @"^[a-zA-Z0-9][a-zA-Z0-9._-]*$";
                    if (!Regex.IsMatch(package, pattern) || (action == "uninstall" && package.Equals("pip", StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException("包名无效 / Invalid package");
                }

                if (action == "repair" && !Inspect(plugin).CanRepair)
                    throw new InvalidOperationException("请检查插件配置和依赖文件 / Check plugin settings and requirements");
                job.Action = action;
                job.State = "running";
                job.Progress = 5;
                job.Error = "";
                job.Lines.Clear();
                var source = job.Source = CancellationTokenSource.CreateLinkedTokenSource(token);
                _ = Task.Run(() => Execute(plugin, job, action, python, package, source));
                return Snapshot(plugin, job);
            }
            job.Listing = true;
        }
        try
        {
            var active = RequireActive(plugin);
            var json = await EnvironmentProcess.Run(plugin.Python(active.Generation), plugin.Root,
                ["-m", "pip", "list", "--format=json"], token);
            return JsonSerializer.Deserialize<JsonElement>(json);
        }
        finally { lock (job.Gate) job.Listing = false; }
    }

    private static Active RequireActive(Plugin plugin) => plugin.Read() is { } a && plugin.Ready(a) ? a :
        throw new InvalidOperationException("请创建或重建环境 / Create or rebuild the environment");

    private static async Task Execute(Plugin p, Job job, string action, string python, string package, CancellationTokenSource source)
    {
        var token = source.Token;
        string? cleanup = null;
        string state = "succeeded", error = "";
        try
        {
            var old = action is "repair" or "rebuild" or "delete" ? ReadForRepair(p) : p.Read();
            token.ThrowIfCancellationRequested();
            if (action == "delete")
            {
                if (old != null)
                {
                    var dir = p.Folder(old.Generation);
                    CheckDirectory(dir);
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                }
                lock (job.Gate) File.Delete(p.Pointer);
                return;
            }
            var creating = action is "create" or "rebuild" or "repair";
            if (creating && action == "create" && old != null) throw new InvalidOperationException("环境已存在 / Environment exists");
            var hash = creating || action == "install" ? p.Hash() : null;
            Active active;
            if (creating)
            {
                if (python == "") python = File.Exists(old?.BasePython) ? old.BasePython :
                    EnvironmentProcess.Interpreters().FirstOrDefault() ?? "";
                if (!Path.IsPathFullyQualified(python) || !File.Exists(python) ||
                    !Regex.IsMatch(Path.GetFileName(python), @"^python(3(\.\d+)?)?(\.exe)?$", RegexOptions.IgnoreCase))
                    throw new ArgumentException("请选择 Python 解释器 / Select a Python interpreter");
                Directory.CreateDirectory(p.Home);
                var generation = Guid.NewGuid();
                cleanup = p.Folder(generation);
                job.Log("python -m venv");
                await EnvironmentProcess.Run(python, p.Home, ["-m", "venv", cleanup], token, job.Log);
                var version = await EnvironmentProcess.Run(p.Python(generation), p.Home, ["--version"], token);
                // Record the real base even when the selected interpreter belongs to the old venv.
                var basePython = await EnvironmentProcess.Run(p.Python(generation), p.Home,
                    ["-c", "import sys; print(sys._base_executable)"], token);
                if (!File.Exists(basePython)) throw new IOException("基础解释器不可用 / Base interpreter unavailable");
                active = new(generation, basePython, version, hash);
            }
            else active = RequireActive(p);
            lock (job.Gate) job.Progress = 55;
            async Task Pip(params string[] args)
            {
                job.Log("pip " + args[0]);
                await EnvironmentProcess.Run(p.Python(active.Generation), p.Root, ["-m", "pip", .. args], token, job.Log);
            }
            if (creating || action == "install")
            {
                if (p.Requirements != null) await Pip("install", "-r", p.Requirements);
                lock (job.Gate) job.Progress = 90;
                await Pip("check");
                token.ThrowIfCancellationRequested();
                if (p.Hash() != hash)
                    throw new InvalidOperationException("安装期间依赖已变化，请重试 / Requirements changed during installation, retry");
                lock (job.Gate) p.Save(active with { Hash = hash });
                cleanup = creating && old != null ? p.Folder(old.Generation) : null;
            }
            else if (action == "add") await Pip("install", package);
            else if (action == "upgrade") await Pip("install", "--upgrade", package);
            else if (action == "uninstall") await Pip("uninstall", "-y", package);
            else await Pip("check");
        }
        catch (OperationCanceledException) { state = "cancelled"; }
        catch (Exception e) { state = "failed"; error = e.Message; }
        finally
        {
            try
            {
                if (cleanup != null && Directory.Exists(cleanup))
                {
                    CheckDirectory(cleanup);
                    Directory.Delete(cleanup, true);
                }
            }
            catch (Exception e) { job.Log(e.Message); }
            lock (job.Gate)
            {
                job.State = state;
                job.Error = error;
                if (state == "succeeded") job.Progress = 100;
                job.Source = null;
                source.Dispose();
            }
        }
    }
}
