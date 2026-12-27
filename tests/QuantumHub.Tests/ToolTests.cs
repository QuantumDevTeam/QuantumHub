// #<UNRV>
using System.Text.Json.Nodes;
using QuantumHub.Cli;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Core.Plugins;
using Xunit;
using static QuantumHub.Tests.TestHub;

namespace QuantumHub.Tests;

/// <summary>Команды для нейронок: описания методов в манифестах, вызов с полями, ожидание событий и подсказка.</summary>
public sealed class ToolTests
{
    [Fact]
    public void Every_plugin_describes_its_methods_correctly()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "QuantumHub.sln"))) folder = folder.Parent!;
        var sources = Path.Combine(folder.FullName, "plugins");

        foreach (var file in Directory.GetDirectories(sources).Select(plugin => Path.Combine(plugin, "plugin.jsonc")).Where(File.Exists))
        {
            var manifest = ManifestReader.Parse(File.ReadAllText(file));
            var code = string.Concat(Directory.GetFiles(Path.GetDirectoryName(file)!, "*.cs").Select(File.ReadAllText));

            // Описание метода, которого нет в коде, хуже, чем никакого.
            foreach (var name in manifest.Tools.Select(tool => tool.Method).Concat(manifest.Events.Select(item => item.Topic)))
                Assert.True(code.Contains($"\"{name}\""), $"{manifest.Id}: {name}");
            Assert.All(manifest.Tools.SelectMany(tool => tool.Parameters), parameter => Assert.Contains(parameter.Type, new[] { "string", "number", "boolean", "array", "object" }));
        }
    }

    [Theory]
    [InlineData("""{ "method": "a.b" }""")]
    [InlineData("""{ "method": "a b", "description": "x" }""")]
    [InlineData("""{ "method": "a", "description": "x", "text": "y", "parameters": [ { "name": "z" } ] }""")]
    [InlineData("""{ "method": "a", "description": "x", "parameters": [ { "name": "z" }, { "name": "z" } ] }""")]
    [InlineData("""{ "method": "a", "description": "x" }, { "method": "a", "description": "y" }""")]
    public void A_bad_description_is_refused(string tools) =>
        Assert.Throws<InvalidDataException>(() => ManifestReader.Parse($$"""{ "id": "a.b", "version": "1.0.0", "tools": [ {{tools}} ] }"""));

    [Fact]
    public void Fields_take_their_types_from_the_description()
    {
        var tool = new Tool { Method = "m", Parameters = { new ToolParameter { Name = "id", Type = "string" } } };

        Assert.Equal("""{"id":"42","volume":0.5,"on":true,"name":"a=b"}""", ToolCommands.Body(tool, ["id=42", "volume=0.5", "on=true", "name=a=b"]).ToJsonString());
        Assert.Equal("""{"id":42}""", ToolCommands.Body(null, ["id=42"]).ToJsonString());
    }

    [Fact]
    public async Task The_cli_lists_tools_and_calls_with_fields()
    {
        await using var hub = await StartAsync(0, Uuid);
        await using var client = await hub.ConnectAsync();
        await PluginArchive.InstallAsync(hub, client, """
            { "id": "acme.lamp", "name": "Lamp", "version": "1.0.0", "icons": { "lamp": "lamp.png" },
              "tools": [ { "method": "lamp.set", "description": "Turns the lamp on.", "parameters": [ { "name": "on", "type": "boolean", "required": true } ], "ask": true } ],
              "events": [ { "topic": "lamp.changed", "description": "The lamp changed." } ] }
            """);

        var text = (await CliAsync(hub, "tools", "lamp")).Output;
        Assert.Contains("lamp.set on  (ASK FIRST)", text);
        Assert.Contains("event lamp.changed", text);
        var json = JsonNode.Parse((await CliAsync(hub, "tools", "acme.lamp", "--json")).Output)!;
        Assert.Equal("lamp.set", (string?)json[0]!["tools"]![0]!["method"]);
        Assert.Equal(CliApp.Failed, (await CliAsync(hub, "tools", "nothing")).Code);

        Assert.Equal(CliApp.Ok, (await CliAsync(hub, "call", Uuid, "value.submit", "--arg", "kind=uuid", "--arg", "value=fields")).Code);
        Assert.Equal("fields", (await CliAsync(hub, "call", Uuid, "value.latest")).Output.Trim());
        Assert.Equal(CliApp.Usage, (await CliAsync(hub, "call", Uuid, "value.submit", "--arg", "kind")).Code);
    }

    [Fact]
    public async Task Watch_waits_for_an_event_or_the_time_limit()
    {
        await using var hub = await StartAsync(0);
        await using var client = await hub.ConnectAsync();

        var watching = CliAsync(hub, "watch", "lamp.changed", "-n", "1", "--timeout", "20", "--json");
        while (!watching.IsCompleted)
        {
            await client.PublishAsync("lamp.changed", HubPayload.Json(new { on = true }));
            await Task.WhenAny(watching, Task.Delay(50));
        }

        var (code, output, _) = await watching;
        Assert.Equal(CliApp.Ok, code);
        Assert.True((bool)JsonNode.Parse(output)!["data"]!["on"]!);
        Assert.Equal(CliApp.Failed, (await CliAsync(hub, "watch", "lamp.changed", "-n", "1", "--timeout", "0.2")).Code);
        Assert.Equal(CliApp.Usage, (await CliAsync(hub, "watch")).Code);
    }

    [Fact]
    public async Task The_guide_is_a_ready_skill()
    {
        var folder = Path.Combine(Path.GetTempPath(), "qh-tests", Guid.NewGuid().ToString("N"));
        try
        {
            Assert.StartsWith("---", (await CliAsync(null, "guide")).Output);
            Assert.Equal(CliApp.Ok, (await CliAsync(null, "guide", "--save", folder)).Code);
            Assert.Contains("name: quantumhub", File.ReadAllText(Path.Combine(folder, "SKILL.md")));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    private static async Task<(int Code, string Output, string Error)> CliAsync(TestHub? hub, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        string[] all = hub is null ? args : [.. args, "--instance", hub.Endpoint.Instance];
        var code = await new CliApp(output, error).RunAsync(all);
        return (code, output.ToString(), error.ToString());
    }
}
