using System.Text.Json;
using ToolHub.App.Models;
using ToolHub.App.Utils;

namespace ToolHub.App.Tests;

public sealed class ArgsSpecContractTests
{
    [Fact]
    public void SharedCases_ShouldMatchBackendArgumentCompiler()
    {
        var contractPath = Path.Combine(AppContext.BaseDirectory, "contracts", "args-spec-cases.json");
        var contract = JsonSerializer.Deserialize<ArgsSpecContract>(
            File.ReadAllText(contractPath),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        Assert.NotNull(contract);
        Assert.NotEmpty(contract!.Cases);
        foreach (var testCase in contract.Cases)
        {
            var actual = ArgsSpecCompiler.BuildArguments(
                testCase.ArgsSpec,
                testCase.ArgsTemplate,
                testCase.Values
            );

            Assert.Equal(testCase.Expected, actual);
        }
    }

    private sealed class ArgsSpecContract
    {
        public List<ArgsSpecCase> Cases { get; set; } = [];
    }

    private sealed class ArgsSpecCase
    {
        public string Name { get; set; } = string.Empty;

        public string ArgsTemplate { get; set; } = string.Empty;

        public ArgsSpecV1? ArgsSpec { get; set; }

        public Dictionary<string, string?> Values { get; set; } = [];

        public List<string> Expected { get; set; } = [];
    }
}
