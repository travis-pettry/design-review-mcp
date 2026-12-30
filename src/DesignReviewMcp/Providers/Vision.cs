using ModelContextProtocol;

namespace DesignReviewMcp;

/// <summary>Sends reviews to the configured provider. Provider details live in the other partial files.</summary>
public sealed partial class Vision(Settings settings, ILogger<Vision> logger) : IVision
{
    public async Task<string> Ask(string prompt, Picture[] pictures, CancellationToken ct)
    {
        var dir = Directory.CreateTempSubdirectory("design-review-mcp-");
        try
        {
            return settings.Harness switch
            {
                Harness.Claude => await AskClaude(prompt, pictures, ct),
                Harness.Copilot => await AskCopilot(prompt, pictures, dir.FullName, ct),
                Harness.Codex => await AskCodex(prompt, pictures, dir.FullName, ct),
                _ => throw new InvalidOperationException("Unknown harness.")
            };
        }
        catch (Exception e) when (e is not (McpException or OperationCanceledException))
        {
            throw new McpException(
                $"{settings.Harness} review failed ({e.GetType().Name}). "
                + "Check installation, login, model access and image limits.");
        }
        finally
        {
            try
            {
                dir.Delete(true);
            }
            catch (IOException)
            {
                logger.LogWarning("Unable to remove temporary review directory.");
            }
        }
    }

    public async Task<Readiness> Probe(CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(15));

        try
        {
            return settings.Harness switch
            {
                Harness.Claude => await ProbeClaude(limit.Token),
                Harness.Copilot => await ProbeCopilot(limit.Token),
                Harness.Codex => await ProbeCodex(limit.Token),
                _ => throw new InvalidOperationException("Unknown harness.")
            };
        }
        catch when (!ct.IsCancellationRequested)
        {
            return new("Probe unavailable", null, null);
        }
    }
}
