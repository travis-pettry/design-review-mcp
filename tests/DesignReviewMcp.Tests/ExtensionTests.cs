using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;

namespace DesignReviewMcp.Tests;

public sealed class ExtensionTests : IDisposable
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory();
    private readonly Settings settings;

    public ExtensionTests()
    {
        settings = new Settings
        {
            Extensions = [new() { Package = "sample" }],
            Updates = new()
            {
                Directory = temp.FullName,
                NpmCli = Path.Combine(temp.FullName, "missing.js")
            }
        };
    }

    private string PackageFolder => Path.Combine(temp.FullName, "sample");

    public void Dispose() => temp.Delete(true);

    [Fact]
    public void IntervalBoundary()
    {
        var now = DateTimeOffset.UtcNow;

        Assert.True(Extensions.Due(null, now, 24));
        Assert.False(Extensions.Due(now, now.AddHours(23), 24));
        Assert.True(Extensions.Due(now, now.AddHours(24), 24));
    }

    [Theory]
    [InlineData("../other")]
    [InlineData("https://example.org")]
    [InlineData("--global")]
    [InlineData("x;install")]
    public void RejectUntrustedSource(string name) =>
        Assert.False(new ExtensionSpec { Package = name }.Valid());

    [Fact]
    public async Task RestartLockAndOfflineRecovery()
    {
        var state = await WriteState(DateTimeOffset.UtcNow);
        var extensions = Create();
        var other = Create();

        await Assert.ThrowsAsync<McpException>(() => extensions.Refresh("unknown", true, default));

        var lockFile = Path.Combine(PackageFolder, "update.lock");
        using (File.Open(lockFile, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
        {
            Assert.Equal("Busy", (await other.Refresh(null, true, default)).Single().Outcome);
        }

        Assert.Equal(state, (await other.Refresh(null, false, default)).Single());

        var failed = (await extensions.Refresh(null, true, default)).Single();
        Assert.StartsWith("Failed", failed.Outcome);
        Assert.Equal("1.0.0", failed.Version);
        Assert.Equal(failed, (await other.Refresh(null, false, default)).Single());
    }

    [Fact]
    public async Task NextCheckFollowsPersistedCheckTime()
    {
        var now = DateTimeOffset.UtcNow;
        var extensions = Create();

        // Nothing recorded, so a check is overdue but still waits for the minimum delay.
        Assert.Equal(TimeSpan.FromMinutes(5), extensions.NextCheckDelay(now));

        await WriteState(now.AddHours(-20));
        Assert.Equal(TimeSpan.FromHours(4), extensions.NextCheckDelay(now));

        settings.Updates.IntervalHours = 8760;
        Assert.Equal(TimeSpan.FromDays(1), extensions.NextCheckDelay(now));
    }

    [Fact]
    public async Task WorkerChecksOverdueExtensionsAndStops()
    {
        await WriteState(DateTimeOffset.UtcNow.AddDays(-2));
        var extensions = Create();
        using var worker = new ExtensionUpdateWorker(
            settings,
            extensions,
            NullLogger<ExtensionUpdateWorker>.Instance);

        await worker.StartAsync(default);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!Outcome().StartsWith("Failed"))
        {
            await Task.Delay(25, timeout.Token);
        }

        Assert.False(worker.ExecuteTask!.IsCompleted);
        await worker.StopAsync(timeout.Token);
        Assert.True(worker.ExecuteTask.IsCompleted);

        string Outcome() => extensions.Status(new("", null, null)).Extensions.Single().Outcome;
    }

    [Fact]
    public async Task CritiqueCombinesCoreGuidesWithFocus()
    {
        const string name = "modern-web-guidance";
        settings.Extensions = [new() { Package = name }];
        var package = Path.Combine(temp.FullName, name, "1.0.0", "node_modules", name);
        var skill = Path.Combine(package, "skills", name);
        Directory.CreateDirectory(skill);
        await File.WriteAllTextAsync(Path.Combine(package, "package.json"), "{}");
        await File.WriteAllTextAsync(
            Path.Combine(temp.FullName, name, "state.json"),
            JsonSerializer.Serialize(new ExtensionState(name, "1.0.0", DateTimeOffset.UtcNow, "Current")));

        // Stands in for the real CLI: search always finds "forms" and the typography guide is missing.
        await File.WriteAllTextAsync(Path.Combine(skill, "modern-web.mjs"), """
            const [command, value] = process.argv.slice(2);
            if (value === "typography") process.exit(1);
            console.log(command === "search" ? '[{"id":"forms"}]' : `guide:${value}`);
            """);
        var extensions = Create();

        var (coreIds, coreText) = await extensions.Guide(ReviewTask.Critique, null, default);
        Assert.Equal($"{name}@1.0.0/color,css-layout", coreIds);
        Assert.Contains("guide:color", coreText);
        Assert.Contains("guide:css-layout", coreText);

        var (focusedIds, _) = await extensions.Guide(ReviewTask.Critique, "Check the forms", default);
        Assert.Equal($"{name}@1.0.0/color,css-layout,forms", focusedIds);

        var (otherIds, _) = await extensions.Guide(new("Compare"), null, default);
        Assert.Equal($"{name}@1.0.0/forms", otherIds);
    }

    private Extensions Create() => new(settings, NullLogger<Extensions>.Instance);

    private async Task<ExtensionState> WriteState(DateTimeOffset lastCheck)
    {
        var installed = Path.Combine(PackageFolder, "1.0.0", "node_modules", "sample");
        Directory.CreateDirectory(installed);
        await File.WriteAllTextAsync(Path.Combine(installed, "package.json"), "{}");

        var state = new ExtensionState("sample", "1.0.0", lastCheck, "Current");
        await File.WriteAllTextAsync(Path.Combine(PackageFolder, "state.json"), JsonSerializer.Serialize(state));
        return state;
    }
}
