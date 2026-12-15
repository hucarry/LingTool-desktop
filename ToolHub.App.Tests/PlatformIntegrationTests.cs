using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;

namespace ToolHub.App.Tests;

public sealed class PlatformIntegrationTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("ToolHub-v15-");
    private readonly ServiceProvider services;
    private readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web);
    public PlatformIntegrationTests()
    {
        services = AppServiceRegistration.BuildServiceProvider(folder.FullName,
            Path.Combine(folder.FullName, "tools.json"), json, _ => { });
    }
    public void Dispose()
    {
        services.Dispose();
        folder.Delete(true);
    }

    private async Task<JsonNode> Call(string domain, string action, object? data = null, bool error = false)
    {
        var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = new MessageContext(x => tcs.TrySetResult(x), _ => null, (_, _, purpose) => purpose, json);
        var requestId = Guid.NewGuid().ToString();
        services.GetRequiredService<IMessageRouter>().Dispatch(context, JsonSerializer.Serialize(new
        {
            type = "platformRequest", domain, action, input = data ?? new {}, requestId
        }));
        var reply = Assert.IsType<JsonObject>(await tcs.Task.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(requestId, reply["requestId"]!.ToString());
        Assert.Equal("platformResult", reply["type"]!.ToString());
        Assert.True(error == (reply["error"] != null), reply.ToString());
        return reply[error ? "error" : "result"]!;
    }

    [Fact]
    public async Task DialogAndBackupResponsesAreCorrelated()
    {
        Assert.Equal("importPlugin", (await Call("dialog", "open")).ToString());
        Assert.Equal("exportPlugin", (await Call("dialog", "save")).ToString());
        await Call("unknown", "list", error: true);
        var file = (await Call("catalog", "create"))[0]!.ToString();
        await Call("catalog", "restore", new { file, confirm = false }, true);
        Assert.Equal(2, (await Call("catalog", "restore", new { file, confirm = true })).AsArray().Count);
        await Call("ai", "explain", new { confirmed = false }, true);
    }

    [Fact]
    public async Task PluginEnvironmentAndWorkflowShareAnInterpreter()
    {
        const string id = "bridge.demo";
        var src = folder.CreateSubdirectory("source").FullName;
        File.WriteAllText(Path.Combine(src, "plugin.json"), JsonSerializer.Serialize(new {
            id, name = "Bridge Demo", version = "1.0.0", runtime = new { type = "python", entry = "main.py" },
            argsSpec = new { version = 1, fields = new[] {new {name = "text",kind = "text"}},
                argv = new[] {new {kind = "field",field = "text"}} }
        }));
        File.WriteAllText(Path.Combine(src, "main.py"), "import sys\nassert sys.prefix != sys.base_prefix\nprint(sys.argv[1] + ' OK')\n");
        var zip = Path.Combine(folder.FullName, "demo.toolhub");
        ZipFile.CreateFromDirectory(src,zip);
        var path = (await Call("dialog", "stage", new {base64 = Convert.ToBase64String(File.ReadAllBytes(zip))})).ToString();
        Assert.Equal(id,(await Call("plugins", "inspect", new {path}))["id"]!.ToString());
        await Call("plugins", "install", new {id,path,confirm=true});
        await Call("runtimes", "create", new {id});
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        JsonNode state;
        do {await Task.Delay(200,timeout.Token); state=await Call("runtimes","status",new {id});}
        while(state["state"]!.ToString()=="running");
        Assert.True(state["ready"]!.GetValue<bool>(),state.ToString());
        var support=services.GetRequiredService<ToolExecutionSupport>();
        var context=new MessageContext(_=>{}, _=>null, (_,_,_)=>null,json);
        Assert.True(support.TryResolveRunnableTool(context,id,out var tool));
        Assert.True(support.TryBuildResolvedRunCommand(context,tool,new Dictionary<string,string?>{{"text","Test"}},null,out var command));
        Assert.Equal(state["python"]!.ToString(),command.CommandPath,ignoreCase:true);
        Assert.DoesNotContain("PYTHONHOME", ProcessStartInfoFactory.Build(command).Environment.Keys);
        Assert.Contains("Activate.ps1", TerminalSessionSetupBuilder.BuildSessionSetupCommand(ShellKind.PowerShell,"python",command.CommandPath),StringComparison.OrdinalIgnoreCase);
        Assert.Contains("activate.bat", TerminalSessionSetupBuilder.BuildSessionSetupCommand(ShellKind.Cmd,"python",command.CommandPath),StringComparison.OrdinalIgnoreCase);
        var flow=await Call("workflows","save",new {name="Two steps",steps=new[]{
            new {id="one",toolId=id,args=new {text="Start"}},
            new {id="two",toolId=id,args=new {text="${steps.one.stdout}"}}
        }});
        var runId=(await Call("workflows","run",new {id=flow["id"]!.ToString()}))["runId"]!.ToString();
        do {await Task.Delay(100,timeout.Token); state=await Call("workflows","status",new {runId});}
        while(state["status"]!.ToString() is "running" or "queued");
        Assert.True(state["status"]!.ToString()=="succeeded",state.ToString());
        Assert.Equal("Start OK OK",state["steps"]![1]!["stdout"]!.ToString().Trim());
        await Call("plugins","disable",new {id});
        Assert.Null(services.GetRequiredService<IToolRegistry>().GetToolById(id));
        await Call("plugins","uninstall",new {id,confirm=true});
        Assert.Empty((await Call("plugins","list")).AsArray());
    }
}
