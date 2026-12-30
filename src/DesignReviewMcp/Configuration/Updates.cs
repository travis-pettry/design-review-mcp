namespace DesignReviewMcp;

public class Updates
{
    public bool Enabled { get; set; } = true;
    public int IntervalHours { get; set; } = 24;
    public int TimeoutSeconds { get; set; } = 90;
    public string? Directory { get; set; }
    public string? NpmCli { get; set; }
}
