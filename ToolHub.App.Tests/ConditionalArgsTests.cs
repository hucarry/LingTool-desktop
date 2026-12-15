using ToolHub.App.Models;
using ToolHub.App.Utils;

namespace ToolHub.App.Tests;

public sealed class ConditionalArgsTests
{
    [Fact]
    public void HiddenFieldsSkipOptionsDefaultsAndSwitches()
    {
        var spec = new ArgsSpecV1
        {
            Fields = [
                new() { Name = "mode", DefaultValue = "simple" },
                new() { Name = "file", Group = " Output ", DefaultValue = "out", VisibleWhen = new() { Field = " mode ", Value = "full" } },
                new() { Name = "log", Kind = "flag", VisibleWhen = new() { Field = "file", Value = "out" } }
            ],
            Argv = [
                new() { Value = "run" }, new() { Value = "--file" }, new() { Kind = "field", Field = "file" },
                new() { Kind = "switch", Field = "log", WhenTrue = "--log", WhenFalse = "--quiet" }
            ]
        };
        Assert.Equal("Output", ArgsSpecCompiler.Normalize(spec)!.Fields[1].Group);
        var values = new Dictionary<string, string?> { ["log"] = "true" };
        Assert.Equal(new[] { "run" }, ArgsSpecCompiler.BuildArguments(spec, null, values));
        values["mode"] = "full";
        Assert.Equal(new[] { "run", "--file", "out", "--log" }, ArgsSpecCompiler.BuildArguments(spec, null, values));
        spec.Argv.Clear();
        spec.Fields[0].VisibleWhen = new() { Field = "file", Value = "out" };
        Assert.Equal(new[] { "run" }, ArgsSpecCompiler.BuildArguments(spec, "run --file {file} {log}", values));
    }
}
