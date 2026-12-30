namespace DesignReviewMcp;

public sealed class Settings
{
    public string Harness { get; set; } = "Codex";
    public string Model { get; set; } = "gpt-6-sol";
    public string CodexPath { get; set; } = "codex";
    public int TimeoutSeconds { get; set; } = 180;
    public int MaxImages { get; set; } = 8;
    public Policy Policy { get; set; } = new();
    public Updates Updates { get; set; } = new();
    public ExtensionSpec[] Extensions { get; set; } = [];

    public bool Valid() =>
        Harness is "Codex" or "Copilot" or "Claude"
        && !string.IsNullOrWhiteSpace(Model)
        && TimeoutSeconds is > 0 and <= 3600
        && MaxImages is >= 3 and <= 32
        && Policy is { Target: >= 1 and <= 10, MaxCycles: > 0, StallCycles: > 0 }
        && Updates is { IntervalHours: > 0 and <= 8760, TimeoutSeconds: > 0 and <= 3600 }
        && Extensions.All(extension => extension.Valid())
        && Extensions.Select(extension => extension.Package).Distinct().Count() == Extensions.Length;
}
