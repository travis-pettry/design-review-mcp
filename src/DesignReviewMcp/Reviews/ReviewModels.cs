namespace DesignReviewMcp;

public record Finding(
    string Id,
    string Severity,
    string Category,
    string Location,
    string Problem,
    string Correction,
    string Status);

public record Score(int Value, string Reason);

public record Scores(Score Hierarchy, Score Spacing, Score Typography, Score Consistency, Score? Fidelity);

public record Assessment(Finding[] Findings, Scores Scores, string ImplementationPrompt);

public record ReviewResult(
    Finding[] Findings,
    Scores Scores,
    string ImplementationPrompt,
    Policy Policy,
    string Guidance);
