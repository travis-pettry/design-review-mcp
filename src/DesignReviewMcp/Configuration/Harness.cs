using System.Text.Json.Serialization;

namespace DesignReviewMcp;

/// <summary>The provider that carries out reviews.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Harness>))]
public enum Harness
{
    Codex,
    Copilot,
    Claude
}
