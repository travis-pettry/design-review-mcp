using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using SkiaSharp;

namespace DesignReviewMcp.Tests;

public class ReviewTests
{
    private static readonly Score Good = new(8, "Clear");

    private static readonly Finding Previous =
        new("A", "high", "layout", "footer", "overlap", "separate", "Open");

    [Fact]
    public async Task VerificationMapsReferenceAndPrior()
    {
        var settings = new Settings();
        var extensions = new Extensions(settings, NullLogger<Extensions>.Instance);
        var tools = new ReviewTools(new(settings, extensions, new FakeVision()), extensions);
        var image = Pixel();

        var result = await tools.Verify(image, image, [Previous], image, "Preserve navigation");

        Assert.Equal("Regression", result.Findings[1].Status);
        Assert.Equal(8, result.Scores.Fidelity!.Value);
        Assert.Equal("skipped", result.Guidance);
        await Assert.ThrowsAsync<McpException>(() => tools.Responsive([image]));
    }

    [Fact]
    public async Task BothInputsAgree()
    {
        var shot = Pixel();
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, Convert.FromBase64String(shot.Base64!));

            Assert.Equal(await shot.Read("test", default), await new Screenshot(path).Read("test", default));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("relative.png", null)]
    [InlineData(null, "oops!")]
    [InlineData(null, "QUJD")]
    [InlineData("file", "QUJD")]
    public Task InvalidImages(string? path, string? data) =>
        Assert.ThrowsAsync<McpException>(() => new Screenshot(path, data).Read("test", default));

    [Fact]
    public void ValidateOutput()
    {
        AssertRejected("oops", reference: false);
        AssertRejected(Answer(true), reference: false);
        AssertRejected(Answer(false), reference: true);
        AssertRejected(Answer(false).Replace("\"value\":8", "\"value\":11"), reference: false);
        AssertRejected(Answer(false, Previous, Previous), reference: false);
        AssertRejected(Answer(false), reference: false, Previous);
        AssertRejected(Answer(false, Previous), reference: false, Previous);
        AssertRejected(
            Answer(false, Previous with { Status = "Resolved", Severity = "low" }),
            reference: false,
            Previous);
        AssertRejected(
            Answer(false, Previous with { Status = "Unverifiable", Severity = "low" }),
            reference: false,
            Previous);

        var accepted = Reviewer.Parse(
            Answer(false, Previous with { Status = "Unverifiable" }),
            reference: false,
            [Previous]);
        Assert.Equal("Unverifiable", accepted.Findings.Single().Status);
    }

    [Fact]
    public void PolicyReachesPrompts()
    {
        var settings = new Settings { Policy = new() { Target = 9, MaxCycles = 5 } };

        var rules = new ReviewPrompts(settings).Improve("Review checkout");

        Assert.Contains("9/10", rules);
        Assert.Contains("5 fix cycles", rules);
        Assert.Contains("verify_fixes", rules);
    }

    [Fact]
    public async Task OnlyCritiqueUsesTheCritiqueMethod()
    {
        var settings = new Settings();
        var extensions = new Extensions(settings, NullLogger<Extensions>.Instance);
        var vision = new RecordingVision();
        var tools = new ReviewTools(new(settings, extensions, vision), extensions);

        var critique = await tools.Critique(Pixel());
        Assert.Equal("unavailable", critique.Guidance);
        Assert.Contains(ReviewTask.Critique.Method.ReplaceLineEndings(), vision.Prompt.ReplaceLineEndings());

        Assert.Equal("skipped", (await tools.Critique(Pixel(), web: false)).Guidance);

        await tools.Responsive([Pixel(), Pixel()]);
        Assert.DoesNotContain("Check for overlap", vision.Prompt);
    }

    private static void AssertRejected(string answer, bool reference, params Finding[] prior) =>
        Assert.Throws<McpException>(() => Reviewer.Parse(answer, reference, prior.Length == 0 ? null : prior));

    private static string Answer(bool reference, params Finding[] findings)
    {
        var scores = new Scores(Good, Good, Good, Good, reference ? Good : null);
        return JsonSerializer.Serialize(new Assessment(findings, scores, "Recheck."), Reviewer.Json);
    }

    private static Screenshot Pixel()
    {
        using var bitmap = new SKBitmap(10, 10);
        bitmap.Erase(SKColors.White);
        using var bytes = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return new(Base64: Convert.ToBase64String(bytes.ToArray()));
    }

    private class RecordingVision : IVision
    {
        public string Prompt { get; private set; } = "";

        public Task<string> Ask(string prompt, Picture[] pictures, CancellationToken ct)
        {
            Prompt = prompt;
            return Task.FromResult(Answer(false));
        }
    }

    private class FakeVision : IVision
    {
        public Task<string> Ask(string prompt, Picture[] pictures, CancellationToken ct)
        {
            Assert.Equal(["previous", "current", "reference"], pictures.Select(p => p.Role));
            Assert.Contains("Preserve navigation", prompt);

            return Task.FromResult(Answer(
                true,
                Previous with { Status = "Resolved" },
                Previous with { Id = "B", Status = "Regression" }));
        }
    }
}
