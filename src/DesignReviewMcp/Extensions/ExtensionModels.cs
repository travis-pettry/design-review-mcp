namespace DesignReviewMcp;

public record ExtensionState(string Package, string? Version, DateTimeOffset? LastCheck, string Outcome);

public record Readiness(string Authentication, bool? VisionSupport, int? MaxImages);

public record SystemReport(
    string Harness,
    string Model,
    Readiness Provider,
    ExtensionState[] Extensions,
    Policy Policy);
