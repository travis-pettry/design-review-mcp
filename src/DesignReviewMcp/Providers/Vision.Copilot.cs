using GitHub.Copilot;
using ModelContextProtocol;

namespace DesignReviewMcp;

public sealed partial class Vision
{
    private async Task<Readiness> ProbeCopilot(CancellationToken ct)
    {
        await using var client = new CopilotClient();
        await client.StartAsync(ct);

        var status = await client.GetAuthStatusAsync(ct);
        if (!status.IsAuthenticated)
        {
            return new("Signed out", null, null);
        }

        var model = (await client.ListModelsAsync(ct)).FirstOrDefault(m => m.Id == settings.Model);
        return new(
            "Signed in",
            model?.Capabilities.Supports.Vision,
            model?.Capabilities.Limits.Vision?.MaxPromptImages);
    }

    private async Task<string> AskCopilot(string prompt, Picture[] pictures, string dir, CancellationToken ct)
    {
        await using var client = new CopilotClient();
        await client.StartAsync(ct);

        var models = await client.ListModelsAsync(ct);
        var model = models.FirstOrDefault(m => m.Id == settings.Model);
        if (model == null || model.Capabilities.Supports.Vision != true)
        {
            throw new McpException("Select a vision-capable model available to this Copilot account.");
        }

        if (model.Capabilities.Limits.Vision?.MaxPromptImages is int max && pictures.Length > max)
        {
            throw new McpException(
                $"This Copilot model has an image limit of {max}. Change model or reduce inputs.");
        }

        var session = await client.CreateSessionAsync(
            new SessionConfig
            {
                Model = settings.Model,
                AvailableTools = [],
                WorkingDirectory = dir,
                ConfigDirectory = dir,
                OnPermissionRequest = (_, _) => throw new UnauthorizedAccessException("Review tools disabled.")
            },
            ct);

        try
        {
            var message = new MessageOptions
            {
                Prompt = prompt,
                Attachments = pictures.Select(ToAttachment).ToList()
            };
            var answer = await session.SendAndWaitAsync(message, TimeSpan.FromSeconds(settings.TimeoutSeconds), ct);

            return answer?.Data.Content ?? throw new McpException("No answer from Copilot.");
        }
        finally
        {
            await DeleteSession(client, session);
        }
    }

    private static Attachment ToAttachment(Picture picture) => new AttachmentBlob
    {
        Data = picture.Data,
        MimeType = picture.Mime,
        DisplayName = picture.Role + "." + picture.Mime.Split('/')[1]
    };

    private async Task DeleteSession(CopilotClient client, CopilotSession session)
    {
        try
        {
            await client.DeleteSessionAsync(session.SessionId, CancellationToken.None);
        }
        catch (Exception e) when (e.Message.Contains("Session file not found", StringComparison.OrdinalIgnoreCase))
        {
            // Sessions scoped to the temporary config directory may have no persisted entry.
        }
        catch (Exception)
        {
            logger.LogWarning("Could not confirm removal of the Copilot session.");
        }
        finally
        {
            await session.DisposeAsync();
        }
    }
}
