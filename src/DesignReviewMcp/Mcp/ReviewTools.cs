using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace DesignReviewMcp;

[McpServerToolType]
public class ReviewTools(Reviewer reviewer, Extensions extensions)
{
    private const string ImageInput =
        "Supply each screenshot as {path: absolute local path} or {base64: encoded image}, "
        + "optionally with viewportWidth in CSS pixels. ";

    private const string Image = ImageInput + "Set web=true for HTML/CSS guidance.";

    [McpServerTool(Name = "critique_screenshot", UseStructuredContent = true, ReadOnly = true)]
    [Description(
        "Find visible UI defects and design weaknesses, checked against Modern Web Guidance. "
        + ImageInput + "Web guidance is on by default. Set web=false only when the UI is not a web page.")]
    public Task<ReviewResult> Critique(
        Screenshot screenshot,
        string? prompt = null,
        bool web = true,
        CancellationToken ct = default)
    {
        return reviewer.Run(
            ReviewTask.Critique,
            [("current", screenshot)],
            prompt,
            web,
            prior: null,
            ct);
    }

    [McpServerTool(Name = "compare_against_design", UseStructuredContent = true, ReadOnly = true)]
    [Description("Find differences between the original reference design and current implementation. " + Image)]
    public Task<ReviewResult> Compare(
        Screenshot reference,
        Screenshot current,
        string? prompt = null,
        bool web = false,
        CancellationToken ct = default)
    {
        return reviewer.Run(
            new("Compare current implementation against the reference. "
                + "Preserve intentional deviations specified by focus."),
            [("reference", reference), ("current", current)],
            prompt,
            web,
            prior: null,
            ct);
    }

    [McpServerTool(Name = "verify_fixes", UseStructuredContent = true, ReadOnly = true)]
    [Description(
        "Check previous findings and detect regressions. "
        + "Include the original reference to reassess fidelity. " + Image)]
    public Task<ReviewResult> Verify(
        Screenshot previous,
        Screenshot current,
        Finding[] priorFindings,
        Screenshot? reference = null,
        string? prompt = null,
        bool web = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(priorFindings);

        List<(string, Screenshot)> images = [("previous", previous), ("current", current)];
        if (reference != null)
        {
            images.Add(("reference", reference));
        }

        return reviewer.Run(
            new("Verify fixes in current versus previous. Never assume a cropped or hidden issue is fixed."),
            images.ToArray(),
            prompt,
            web,
            priorFindings,
            ct);
    }

    [McpServerTool(Name = "review_responsive_layout", UseStructuredContent = true, ReadOnly = true)]
    [Description("Check two or more screenshots of the same UI at different viewport widths. " + Image)]
    public Task<ReviewResult> Responsive(
        Screenshot[] screenshots,
        string? prompt = null,
        bool web = false,
        CancellationToken ct = default)
    {
        if (screenshots.Length < 2)
        {
            throw new McpException("Provide at least two viewport screenshots.");
        }

        return reviewer.Run(
            new("Review responsive layout across widths. Allow intentional changes like a collapsed menu. "
                + "Identify affected views."),
            screenshots.Select((screenshot, index) => ($"view-{index + 1}", screenshot)).ToArray(),
            prompt,
            web,
            prior: null,
            ct);
    }

    [McpServerTool(Name = "get_system_status", UseStructuredContent = true, ReadOnly = true)]
    [Description("Read configured model, policy and cached extension status without inference.")]
    public async Task<SystemReport> Status(Vision vision, CancellationToken ct = default)
    {
        return extensions.Status(await vision.Probe(ct));
    }

    [McpServerTool(Name = "update_extensions", UseStructuredContent = true, ReadOnly = false, Destructive = false)]
    [Description(
        "Immediately check and install updates for a configured npm package or all configured extensions. "
        + "Bypasses the update interval.")]
    public async Task<UpdateReport> Update(string? package = null, CancellationToken ct = default)
    {
        return new(await extensions.Refresh(package, manual: true, ct));
    }
}

public record UpdateReport(ExtensionState[] Results);
