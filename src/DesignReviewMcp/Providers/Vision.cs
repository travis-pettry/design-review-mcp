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
                "Claude" => await AskClaude(prompt, pictures, ct),
                "Copilot" => await AskCopilot(prompt, pictures, dir.FullName, ct),
                _ => await AskCodex(prompt, pictures, dir.FullName, ct)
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
                "Claude" => await ProbeClaude(limit.Token),
                "Copilot" => await ProbeCopilot(limit.Token),
                _ => await ProbeCodex(limit.Token)
            };
        }
        catch when (!ct.IsCancellationRequested)
        {
            return new("Probe unavailable", null, null);
        }
    }
}
