using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol;

namespace DesignReviewMcp;

/// <summary>A JSON-RPC conversation with one short-lived <c>codex app-server</c> process.</summary>
public sealed class CodexConnection : IDisposable
{
    private readonly Process process;
    private readonly CancellationToken ct;

    public CodexConnection(string codexPath, string dir, CancellationToken ct)
    {
        this.ct = ct;
        process = Child.Start(
            codexPath,
            dir,
            "app-server", "-c", "mcp_servers={}", "-c", "features.shell_tool=false");

        // Drain stderr so the child never blocks on a full pipe.
        _ = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
    }

    /// <summary>The most recent message from the agent.</summary>
    public string? Answer { get; private set; }

    public Task Notify(string method) => Send(new { method });

    public async Task<JsonElement> Request(int id, string method, object parameters)
    {
        await Send(new { id, method, @params = parameters });

        return await Receive(id) ?? throw new McpException($"Codex finished before answering request {id}.");
    }

    public async Task WaitForTurn()
    {
        // A null id matches no response, so this only returns when the turn completes.
        await Receive(null);
    }

    public void Dispose()
    {
        Child.Stop(process);
        process.Dispose();
    }

    private async Task Send(object message)
    {
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), ct);
    }

    /// <summary>Reads until the expected response arrives, or returns null once the turn completes.</summary>
    private async Task<JsonElement?> Receive(int? expected)
    {
        while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
        {
            using var document = JsonDocument.Parse(line);
            var message = document.RootElement;
            var hasMethod = message.TryGetProperty("method", out var method);

            if (message.TryGetProperty("id", out var id))
            {
                if (hasMethod)
                {
                    // Codex is asking us to run something. Reviews never use tools.
                    await Send(new { id, error = new { code = -32601, message = "Tools disabled" } });
                    continue;
                }

                if (id.GetInt32() != expected)
                {
                    continue;
                }

                if (message.TryGetProperty("error", out _))
                {
                    throw new McpException(
                        $"Codex rejected request {expected}. Check CLI version, model and login.");
                }

                return message.GetProperty("result").Clone();
            }

            if (!hasMethod)
            {
                continue;
            }

            switch (method.GetString())
            {
                case "item/completed":
                    var item = message.GetProperty("params").GetProperty("item");
                    if (item.GetProperty("type").GetString() == "agentMessage")
                    {
                        Answer = item.GetProperty("text").GetString();
                    }

                    break;

                case "turn/completed":
                    var turn = message.GetProperty("params").GetProperty("turn");
                    if (turn.GetProperty("status").GetString() != "completed")
                    {
                        throw new McpException(
                            "Codex could not finish. Check login, model availability, quota and image limits.");
                    }

                    return null;
            }
        }

        throw new McpException("Codex app-server closed. Check CodexPath and CLI version.");
    }
}
