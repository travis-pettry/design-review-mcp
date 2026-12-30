using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;

namespace DesignReviewMcp.Tests;

/// <summary>Runs the Claude provider through the real SDK against a local stand-in for the Claude API.</summary>
public sealed class ClaudeTests : IDisposable
{
    private const string Review = """
        {"findings":[],"scores":{"hierarchy":{"value":8,"reason":"ok"},"spacing":{"value":8,"reason":"ok"},
        "typography":{"value":8,"reason":"ok"},"consistency":{"value":8,"reason":"ok"},"fidelity":null},
        "implementationPrompt":"Nothing to fix."}
        """;

    private static readonly Picture Image = new("current", 10, 10, 375, "image/png", "QUJD");

    private readonly HttpListener api = new();
    private readonly Dictionary<string, string?> environment = [];
    private readonly Vision vision = new(
        new Settings { Harness = Harness.Claude, Model = "claude-opus-5-6" },
        NullLogger<Vision>.Instance);

    private string? authorization;
    private string? betaHeader;
    private JsonNode? request;
    private string stopReason = "end_turn";
    private bool imageSupport = true;
    private int modelStatus = 200;

    public ClaudeTests()
    {
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            var url = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
            probe.Stop();
            api.Prefixes.Add(url + "/");
            SetEnvironment("ANTHROPIC_BASE_URL", url);
        }
        SetEnvironment("ANTHROPIC_API_KEY", "test-key");
        SetEnvironment("ANTHROPIC_AUTH_TOKEN", null);
        api.Start();
        _ = Serve();
    }

    public void Dispose()
    {
        api.Close();
        foreach (var (name, value) in environment)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }

    [Fact]
    public async Task SendsImagesPromptAndSchema()
    {
        var reference = Image with { Role = "reference", Mime = "image/webp" };

        var answer = await vision.Ask("Review this", [reference, Image], default);

        Assert.NotNull(Reviewer.Parse(answer, reference: false, prior: null));
        Assert.Equal("Bearer test-key", authorization);
        Assert.Contains("server-side-fallback-2026-07-01", betaHeader);
        Assert.Equal("claude-opus-5-6", (string?)request!["model"]);
        Assert.Equal("default", (string?)request["fallbacks"]);
        Assert.Equal("medium", (string?)request["output_config"]!["effort"]);
        Assert.True(JsonNode.DeepEquals(Reviewer.Schema, request["output_config"]!["format"]!["schema"]));

        var content = request["messages"]![0]!["content"]!.AsArray();
        Assert.Equal(
            ["Image: reference", null, "Image: current", null, "Review this"],
            content.Select(block => (string?)block!["text"]));
        Assert.Equal("image/webp", (string?)content[1]!["source"]!["media_type"]);
        Assert.Equal("QUJD", (string?)content[3]!["source"]!["data"]);
    }

    [Theory]
    [InlineData("refusal", "declined")]
    [InlineData("max_tokens", "cut off")]
    [InlineData("schema_enforcement_failed", "schema_enforcement_failed")]
    public async Task RejectsUnfinishedAnswers(string reason, string message)
    {
        stopReason = reason;

        var error = await Assert.ThrowsAsync<McpException>(() => vision.Ask("Review", [Image], default));

        Assert.Contains(message, error.Message);
    }

    [Fact]
    public async Task ReportsModelAndSignInStatus()
    {
        Assert.Equal(new Readiness("Signed in", true, null), await vision.Probe(default));

        modelStatus = 404;
        Assert.Equal(new Readiness("Signed in", null, null), await vision.Probe(default));

        modelStatus = 401;
        Assert.Equal(new Readiness("Signed out", null, null), await vision.Probe(default));
        var error = await Assert.ThrowsAsync<McpException>(() => vision.Ask("Review", [Image], default));
        Assert.Contains("ANTHROPIC_API_KEY", error.Message);
        Assert.Null(request);
    }

    [Fact]
    public async Task ChecksImagesBeforeSending()
    {
        await Assert.ThrowsAsync<McpException>(() => vision.Ask("Review", [Image with { Height = 8001 }], default));
        var large = Image with { Data = new string('A', 10_000_001) };
        await Assert.ThrowsAsync<McpException>(() => vision.Ask("Review", [large], default));

        imageSupport = false;
        await Assert.ThrowsAsync<McpException>(() => vision.Ask("Review", [Image], default));
        Assert.Null(request);
    }

    private void SetEnvironment(string name, string? value)
    {
        environment[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
    }

    private async Task Serve()
    {
        try
        {
            while (true)
            {
                var context = await api.GetContextAsync();
                authorization = context.Request.Headers["Authorization"];

                if (context.Request.HttpMethod == "GET")
                {
                    await Reply(context, modelStatus, "application/json", ModelResponse());
                    continue;
                }

                betaHeader = context.Request.Headers["anthropic-beta"];
                request = await JsonNode.ParseAsync(context.Request.InputStream);
                await Reply(context, 200, "text/event-stream", MessageEvents());
            }
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
        {
            // The test has finished.
        }
    }

    private static async Task Reply(HttpListenerContext context, int status, string type, string body)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = type;
        await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body));
        context.Response.Close();
    }

    private string ModelResponse() => modelStatus == 200
        ? JsonSerializer.Serialize(new
        {
            type = "model",
            id = "claude-opus-5-6",
            display_name = "Claude Opus 5.6",
            created_at = "2026-12-01T00:00:00Z",
            capabilities = new
            {
                image_input = new { supported = imageSupport },
                effort = new { supported = true }
            }
        })
        : """{"type":"error","error":{"type":"test_error","message":"test"}}""";

    private string MessageEvents()
    {
        object[] events =
        [
            new
            {
                type = "message_start",
                message = new
                {
                    id = "msg_1",
                    type = "message",
                    role = "assistant",
                    model = "claude-opus-5-6",
                    content = Array.Empty<object>(),
                    stop_reason = (string?)null,
                    usage = new { input_tokens = 1, output_tokens = 1 }
                }
            },
            new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } },
            new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = Review } },
            new { type = "content_block_stop", index = 0 },
            new { type = "message_delta", delta = new { stop_reason = stopReason }, usage = new { output_tokens = 9 } },
            new { type = "message_stop" }
        ];

        return string.Concat(events.Select(item =>
        {
            var json = JsonSerializer.SerializeToElement(item);
            return $"event: {json.GetProperty("type").GetString()}\ndata: {json}\n\n";
        }));
    }
}
