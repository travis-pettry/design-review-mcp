using System.ComponentModel;
using ModelContextProtocol.Server;

namespace DesignReviewMcp;

[McpServerPromptType]
public class ReviewPrompts(Settings settings)
{
    private const string Capture =
        "Supply absolute screenshot paths or Base64. Include viewportWidth when known. "
        + "Set web=true for web UI and web=false for anything else. Keep findings and screenshots locally. ";

    [McpServerPrompt(Name = "critique_ui")]
    [Description("Review visual quality and visible defects.")]
    public string Critique(string screenshot, string focus = "") =>
        $"{Capture}Call critique_screenshot on {screenshot}. Prioritize visible defects. Focus: {focus}";

    [McpServerPrompt(Name = "match_design")]
    [Description("Compare implementation to the intended design.")]
    public string Match(string reference, string current, string focus = "") =>
        $"{Capture}Call compare_against_design with reference {reference} and current {current}. Focus: {focus}";

    [McpServerPrompt(Name = "review_responsive")]
    [Description("Review multiple widths.")]
    public string Responsive(string views) =>
        $"{Capture}Call review_responsive_layout with these views of the same state: {views}. "
        + "Separate intentional changes from lost controls.";

    [McpServerPrompt(Name = "verify_fixes")]
    [Description("Verify previous findings against a fresh capture.")]
    public string Verify(string previous, string current, string reference = "") =>
        $"{Capture}Call verify_fixes with previous {previous}, current {current}, "
        + $"all prior findings and optional reference {reference}. "
        + "Request better evidence for Unverifiable items.";

    [McpServerPrompt(Name = "improve_ui")]
    [Description("Run bounded review and correction cycles.")]
    public string Improve(string goal) =>
        $"{Capture}Goal: {goal}. "
        + "Start with compare_against_design if given a design, otherwise critique_screenshot. "
        + "Use review_responsive_layout across breakpoints. "
        + "Apply authorized fixes from implementationPrompt, capture the same state and call verify_fixes "
        + "with priorFindings, before, after and original design when available. "
        + "Track cycles yourself. Repeat responsive review for multi-view changes. "
        + settings.Policy.Rules();
}
