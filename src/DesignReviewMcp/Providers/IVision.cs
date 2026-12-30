namespace DesignReviewMcp;

public interface IVision
{
    Task<string> Ask(string prompt, Picture[] pictures, CancellationToken ct);
}
