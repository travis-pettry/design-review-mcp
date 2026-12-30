using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol;

namespace DesignReviewMcp;

/// <summary>
/// Installs and reads managed npm packages. All state lives on disk, guarded by a lock file per package,
/// so nothing is remembered between requests.
/// </summary>
public class Extensions(Settings settings, ILogger<Extensions> logger)
{
    private const string Web = "modern-web-guidance";
    private const string WebScript = "skills/modern-web-guidance/modern-web.mjs";
    private const int MaxGuideLength = 8000;

    private static readonly TimeSpan MinCheckDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxCheckDelay = TimeSpan.FromDays(1);

    private static readonly string[] Topics =
    [
        "typography", "color", "dark mode", "accessibility", "forms", "popover",
        "dialog", "grid", "flexbox", "navigation", "responsive", "layout"
    ];

    private readonly Updates updates = settings.Updates;

    private readonly string root = Path.GetFullPath(settings.Updates.Directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DesignReview",
        "extensions"));

    public static bool Due(DateTimeOffset? last, DateTimeOffset now, int hours) =>
        last == null || now - last >= TimeSpan.FromHours(hours);

    public SystemReport Status(Readiness provider) => new(
        settings.Harness,
        settings.Model,
        provider,
        settings.Extensions.Select(spec => Read(spec.Package)).ToArray(),
        settings.Policy);

    /// <summary>Time until the earliest automatic check, bounded so failures are retried without spinning.</summary>
    public TimeSpan NextCheckDelay(DateTimeOffset now)
    {
        var interval = TimeSpan.FromHours(updates.IntervalHours);
        var delay = settings.Extensions
            .Where(spec => spec.AutoUpdate)
            .Select(spec => Read(spec.Package).LastCheck is { } last ? last + interval - now : TimeSpan.Zero)
            .DefaultIfEmpty(MaxCheckDelay)
            .Min();

        return TimeSpan.FromTicks(Math.Clamp(delay.Ticks, MinCheckDelay.Ticks, MaxCheckDelay.Ticks));
    }

    public async Task<ExtensionState[]> Refresh(string? name, bool manual, CancellationToken ct)
    {
        if (name != null && !settings.Extensions.Any(spec => spec.Package == name))
        {
            throw new McpException("Extension is not configured.");
        }

        List<ExtensionState> results = [];
        foreach (var spec in settings.Extensions.Where(spec => name == null || spec.Package == name))
        {
            if (!manual && !spec.AutoUpdate)
            {
                continue;
            }

            try
            {
                results.Add(await Update(spec, manual, ct));
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Extension storage unavailable ({Error}).", e.GetType().Name);
                results.Add(Read(spec.Package) with { Outcome = "Storage unavailable" });
            }
        }

        return results.ToArray();
    }

    /// <summary>
    /// Collects the guides a review always needs plus one matching its focus. Returns their ids and combined text.
    /// </summary>
    public async Task<(string Id, string Text)> Guide(ReviewTask task, string? focus, CancellationToken ct)
    {
        if (!settings.Extensions.Any(spec => spec.Package == Web) || Read(Web).Version is not string version)
        {
            return ("unavailable", "");
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(12));

        var matches = Topics
            .Where(topic => (focus ?? task.Instruction).Contains(topic, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var query = matches.Length == 0 ? "responsive layout" : string.Join(" ", matches);
        var searchNeeded = matches.Length > 0 || task.Guides.Length == 0;

        try
        {
            var folder = Path.Combine(Folder(Web), version);
            var script = Path.Combine(PackageDir(Web, version), WebScript);
            var ids = task.Guides.ToList();
            if (searchNeeded)
            {
                ids.Add(await FindGuide(folder, script, query, limit.Token));
            }

            var guides = await Task.WhenAll(
                ids.Distinct().Select(async id => (Id: id, Text: await TryRetrieve(folder, script, id, limit.Token))));
            var found = guides.Where(guide => guide.Text != null).ToArray();

            return found.Length == 0
                ? ("unavailable", "")
                : ($"{Web}@{version}/{string.Join(",", found.Select(guide => guide.Id))}",
                    string.Join("\n\n", found.Select(guide => guide.Text)));
        }
        catch when (!ct.IsCancellationRequested)
        {
            return ("unavailable", "");
        }
    }

    private string Folder(string name) => Path.Combine(root, name.Replace('/', '+'));

    private string PackageDir(string name, string version) =>
        Path.Combine(Folder(name), version, "node_modules", name);

    private static bool IsStableVersion(string version) => Regex.IsMatch(version, @"\A\d+\.\d+\.\d+\z");

    private ExtensionState Read(string name)
    {
        try
        {
            using var file = File.Open(
                Path.Combine(Folder(name), "state.json"),
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            var state = JsonSerializer.Deserialize<ExtensionState>(file);
            if (state?.Package == name && (state.Version == null || IsInstalled(name, state.Version)))
            {
                return state;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Missing or unreadable state is treated as not installed.
        }

        return new(name, null, null, "Not installed");
    }

    private bool IsInstalled(string name, string version) =>
        IsStableVersion(version) && File.Exists(Path.Combine(PackageDir(name, version), "package.json"));

    private async Task<ExtensionState> Update(ExtensionSpec spec, bool manual, CancellationToken ct)
    {
        var name = spec.Package;
        var dir = Folder(name);
        Directory.CreateDirectory(dir);

        FileStream gate;
        try
        {
            gate = File.Open(
                Path.Combine(dir, "update.lock"),
                FileMode.OpenOrCreate,
                FileAccess.Write,
                FileShare.None);
        }
        catch (IOException)
        {
            return Read(name) with { Outcome = "Busy" };
        }

        using var lease = gate;

        var previous = Read(name);
        var now = DateTimeOffset.UtcNow;
        if (!manual && !Due(previous.LastCheck, now, updates.IntervalHours))
        {
            return previous;
        }

        ExtensionState state;
        try
        {
            var version = await Install(spec, dir, ct);
            state = new(name, version, now, previous.Version == version ? "Current" : "Activated");
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(
                "Update of {Package} failed ({Error}). Check Node, npm, package version and network.",
                name,
                e.GetType().Name);
            state = previous with { LastCheck = now, Outcome = "Failed: " + e.GetType().Name };
        }

        // Replace the state file in one step so readers never see a partial write.
        var temp = Path.Combine(dir, "state.tmp");
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(state), ct);
        File.Move(temp, Path.Combine(dir, "state.json"), true);
        return state;
    }

    /// <summary>Resolves the wanted version, installs it if missing and returns it once validated.</summary>
    private async Task<string> Install(ExtensionSpec spec, string dir, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(updates.TimeoutSeconds));
        var token = timeout.Token;

        var name = spec.Package;
        var npm = updates.NpmCli ?? NodeCommand.FindNpm();
        var version = spec.Version == "latest"
            ? (await NodeCommand.Run(dir, token, npm, "view", name, "version", "--silent")).Trim()
            : spec.Version;

        if (!IsStableVersion(version))
        {
            throw new InvalidDataException();
        }

        var target = Path.Combine(dir, version);
        if (Directory.Exists(target))
        {
            await Validate(target, name, version, token);
            return version;
        }

        var stage = Path.Combine(dir, "stage-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(stage);
            await File.WriteAllTextAsync(Path.Combine(stage, ".mwgrc"), "{\"telemetry\":false}", token);
            await NodeCommand.Run(
                stage,
                token,
                npm, "install", "--prefix", stage,
                "--ignore-scripts", "--no-audit", "--no-fund", "--silent",
                $"{name}@{version}");
            await Validate(stage, name, version, token);
            Directory.Move(stage, target);
            return version;
        }
        finally
        {
            try
            {
                if (Directory.Exists(stage))
                {
                    Directory.Delete(stage, true);
                }
            }
            catch (IOException)
            {
                // A leftover stage folder is harmless and never activated.
            }
        }
    }

    private static async Task Validate(string folder, string name, string version, CancellationToken ct)
    {
        var package = Path.Combine(folder, "node_modules", name);
        var json = await File.ReadAllTextAsync(Path.Combine(package, "package.json"), ct);
        using var metadata = JsonDocument.Parse(json);

        if (metadata.RootElement.GetProperty("name").GetString() != name
            || metadata.RootElement.GetProperty("version").GetString() != version)
        {
            throw new InvalidDataException();
        }

        if (name == Web)
        {
            if (!File.Exists(Path.Combine(package, "skills", "modern-web-guidance", "SKILL.md")))
            {
                throw new InvalidDataException();
            }

            var script = Path.Combine(package, WebScript);
            await RetrieveGuide(folder, script, await FindGuide(folder, script, "responsive layout", ct), ct);
        }
    }

    private static async Task<string> FindGuide(string cwd, string script, string query, CancellationToken ct)
    {
        using var matches = JsonDocument.Parse(await NodeCommand.Run(cwd, ct, script, "search", query));
        var id = matches.RootElement[0].GetProperty("id").GetString()!;
        if (!Regex.IsMatch(id, @"^[a-z0-9][a-z0-9-]*$"))
        {
            throw new InvalidDataException();
        }

        return id;
    }

    /// <summary>Returns null when one guide fails, for example after an update renames it.</summary>
    private async Task<string?> TryRetrieve(string cwd, string script, string id, CancellationToken ct)
    {
        try
        {
            return await RetrieveGuide(cwd, script, id, ct);
        }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException)
        {
            logger.LogWarning("Web guide {Guide} is unavailable.", id);
            return null;
        }
    }

    private static async Task<string> RetrieveGuide(string cwd, string script, string id, CancellationToken ct)
    {
        var guide = await NodeCommand.Run(cwd, ct, script, "retrieve", id);
        if (string.IsNullOrWhiteSpace(guide))
        {
            throw new InvalidDataException();
        }

        return guide[..Math.Min(MaxGuideLength, guide.Length)];
    }
}
