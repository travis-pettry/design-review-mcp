namespace DesignReviewMcp;

public sealed record Policy
{
    public int Target { get; set; } = 8;
    public int MaxCycles { get; set; } = 3;
    public int StallCycles { get; set; } = 2;

    public string Rules() =>
        $"Stop on success (every applicable score >= {Target}/10 and no open or unverifiable high/critical issues), "
        + $"after {MaxCycles} fix cycles, "
        + $"or after {StallCycles} consecutive cycles with neither a confirmed fix nor improvement in a below-target score. "
        + "Report why you stopped and remaining issues.";
}
