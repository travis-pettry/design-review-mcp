namespace DesignReviewMcp;

public record ExtensionState(string Package, string? Version, DateTimeOffset? LastCheck, string Outcome);

public record Readiness(string Authentication, bool? VisionSupport, int? MaxImages);

public record SystemReport(
    Harness Harness,
    string Model,
    Readiness Provider,
    ExtensionState[] Extensions,
    Policy Policy);
