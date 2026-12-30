using System.Diagnostics;
using System.Text.Json;

namespace DesignReviewMcp.Tests;

/// <summary>Starts the real server by command and calls it the way an MCP client would.</summary>
public sealed class StdioTests : IDisposable
{
    private readonly CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
    private readonly Process server;
    private readonly Task<string> log;
    private int nextId;

    public StdioTests()
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(typeof(Settings).Assembly.Location);
        start.Environment["DESIGN_Review__Updates__Enabled"] = "false";
        start.Environment["DESIGN_Review__Harness"] = "Codex";
        start.Environment["DESIGN_Review__CodexPath"] = "no-such-review-program";
        start.Environment["DESIGN_Review__Policy__Target"] = "9";
        server = Process.Start(start)!;
        log = server.StandardError.ReadToEndAsync(timeout.Token);
    }

    public void Dispose()
    {
        Child.Stop(server);
        server.Dispose();
        timeout.Dispose();
    }

    [Fact]
    public async Task DiscoverAndCallWithoutCredentials()
    {
        await Call("initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "test", version = "1" }
        });
        await Send(new { jsonrpc = "2.0", method = "notifications/initialized" });

        var tools = (await Call("tools/list", new { })).GetProperty("tools");
        Assert.Equal(6, tools.GetArrayLength());
        Assert.All(tools.EnumerateArray(), tool => Assert.True(tool.TryGetProperty("outputSchema", out _)));

        var prompts = (await Call("prompts/list", new { })).GetProperty("prompts");
        Assert.Equal(5, prompts.GetArrayLength());

        var prompt = await Call("prompts/get", new { name = "improve_ui", arguments = new { goal = "Review" } });
        Assert.Contains("9/10", prompt.ToString());

        var status = await Call("tools/call", new { name = "get_system_status", arguments = new { } });
        var provider = status.GetProperty("structuredContent").GetProperty("provider");
        Assert.Equal("Probe unavailable", provider.GetProperty("authentication").GetString());

        var invalid = await Call("tools/call", new
        {
            name = "critique_screenshot",
            arguments = new { screenshot = new { base64 = "oops!" } }
        });
        Assert.True(invalid.GetProperty("isError").GetBoolean());
        Assert.Contains("Invalid base64", invalid.ToString());

        await AssertCleanExit();
    }

    [Fact]
    public async Task ToolCallsNeedNoEarlierRequest()
    {
        var invalid = await Call("tools/call", new
        {
            name = "critique_screenshot",
            arguments = new { screenshot = new { base64 = "oops!" } }
        });

        Assert.Contains("Invalid base64", invalid.ToString());
    }

    private async Task AssertCleanExit()
    {
        server.StandardInput.Close();
        await server.WaitForExitAsync(timeout.Token);

        Assert.Equal(0, server.ExitCode);
        Assert.Contains("MCP server ready on stdio", await log);
    }

    private async Task Send(object message)
    {
        await server.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), timeout.Token);
        await server.StandardInput.FlushAsync(timeout.Token);
    }

    private async Task<JsonElement> Call(string method, object parameters)
    {
        var id = ++nextId;
        await Send(new { jsonrpc = "2.0", id, method, @params = parameters });

        while (await server.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
        {
            // Parsing every line also proves that no log output leaks into the protocol stream.
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            if (root.TryGetProperty("id", out var received) && received.GetInt32() == id)
            {
                return root.GetProperty("result").Clone();
            }
        }

        throw new InvalidOperationException(await log);
    }
}
