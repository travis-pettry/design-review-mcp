# design-review-mcp

A stateless .NET 10 stdio server for coding agents that need a second opinion on screenshots. The caller captures images and edits the application. The reviewer sends images and instructions to the selected vision provider and returns findings, scores and a fix prompt.

## Run on Windows x64

Use the .NET 10 runtime for the published build. To rebuild, use a .NET SDK with net10.0 targeting support. Run these commands from the solution directory.

```powershell
dotnet restore
dotnet test -c Release
dotnet publish src/DesignReviewMcp -c Release -o artifacts/server
```

The Copilot SDK acquires its matching CLI runtime during build. The build needs access to NuGet and GitHub releases. Keep the entire publish directory together. Your MCP client starts and stops the server by running the executable. Use [mcp.example.json](mcp.example.json) for clients that accept an mcpServers object. Replace C:\path\to\design-review-mcp with the absolute path of your clone. For Codex, an equivalent client entry is

```toml
[mcp_servers.design-review-mcp]
command = 'C:\path\to\design-review-mcp\artifacts\server\DesignReviewMcp.exe'
args = []
tool_timeout_sec = 210
```

The executable reads newline-delimited JSON-RPC on stdin and exits when the client closes it. Only protocol messages go to stdout. Startup details and update activity go to stderr, so running it by hand shows what it is doing. No port or Windows service is required.

The server is stateless. It remembers nothing between calls, so each call carries everything it needs, such as the previous findings for verify_fixes. Each client gets its own process. Processes share only the extension packages on disk, which are protected by a lock file.

## Choose an account and model

Edit [appsettings.json](src/DesignReviewMcp/appsettings.json) before publishing, or the copy next to the executable after publishing. Restart the MCP after editing. Environment variables with the DESIGN_ prefix and double underscores override nested settings.

| Review.Harness | Review.Model | Prerequisite |
| --- | --- | --- |
| Codex (default) | gpt-6-sol | Sign in with ChatGPT using codex login. Put codex on the client PATH or set Review.CodexPath to the native executable. |
| Copilot | claude-sonnet-4.6 | Sign in through GitHub Copilot CLI using /login and enable the model on your account. |
| Claude | claude-opus-5-6 | Sign in to the Claude Console (see below) or set ANTHROPIC_API_KEY. Uses the Claude API, which is billed separately from a claude.ai plan. |

For instance, to select Copilot set both DESIGN_Review__Harness=Copilot and DESIGN_Review__Model=claude-sonnet-4.6 in the MCP client's server environment. For Claude, set DESIGN_Review__Harness=Claude and DESIGN_Review__Model=claude-opus-5-6, then sign in once:

```powershell
ant auth login   # or set ANTHROPIC_API_KEY, ant CLI: https://platform.claude.com/docs/en/cli-sdks-libraries/cli/quickstart
```

Claude uses the official [Anthropic C# SDK](https://github.com/anthropics/anthropic-sdk-csharp). Claude Opus 5.6 requires 30-day data retention on your Claude organization. If a Claude safety classifier declines a review, the API may retry it on another Claude model. Each image can be up to 7.5 MB and 8000 pixels per side.

Do not put credentials in appsettings. Model access varies by account. Check get_system_status after switching. Unknown or omitted provider limits do not guarantee support. Some vision models allow only one image. Use a model that accepts all inputs. The server never intentionally drops images to fit a limit.

## Tools

All four review calls accept optional prompt (up to 6,000 characters) and web. Web is on by default for critique_screenshot, so set it to false there when the UI is not a web page. It is off by default for the other three, so set it to true for HTML/CSS work. Use PNG, JPEG or WebP, up to 12 MiB and 32 megapixels each, 36 MiB combined, and Review.MaxImages (default 8) or the provider limit if lower. An image object accepts either an absolute local path on the server machine or base64 data. Optional viewportWidth is the CSS width, which can differ from raster pixels.

| Tool | Arguments |
| --- | --- |
| critique_screenshot | screenshot |
| compare_against_design | reference, current |
| verify_fixes | previous, current, priorFindings (previous findings array), optional original reference |
| review_responsive_layout | screenshots array of two or more views of the same UI state |
| get_system_status | No arguments. Probes sign-in and model metadata without inference. Also reports policy and cached extension state. |
| update_extensions | Optional package name. Omit to refresh all configured packages immediately. |

Example arguments for compare_against_design

```json
{
  "reference": { "path": "C:/shots/design.png", "viewportWidth": 375 },
  "current": { "path": "C:/shots/build.png", "viewportWidth": 375 },
  "web": true,
  "prompt": "Check the footer for clipped labels. Preserve the new logo."
}
```

Read structuredContent or the JSON text fallback. Each finding includes id, severity, category, location, problem, correction and status. Score entries contain value (1–10) and reason. Missing or null fidelity means no reference. The result also contains implementationPrompt, policy and guidance (guide version and ID, skipped or unavailable). The caller must keep the previous captures and findings. Do not reuse the same path for an overwritten previous image.

Use the hosted prompts critique_ui, match_design, review_responsive, verify_fixes and improve_ui. Copy the desired [skill folders](skills) into your client's skill directory, for example ~/.agents/skills, preserving each SKILL.md. Check for existing copies before replacing anything. The three skills are also shipped beside the executable. The upstream Modern Web Guidance companion description comes from npm modern-web-guidance 1.0.5 with its license and notices. Its standalone instructions use npx independently of the server's managed CLI.

The calling agent tracks the cycle count, performs authorized edits and decides when to stop using the policy supplied by the server. Default success requires at least 8 in every applicable category and no high or critical outstanding or unverifiable issues. Stop after three cycles or two consecutive cycles without progress. Report unresolved findings even if a limit was reached. Scores are estimates. Verify actual fixes using matched captures.

## External skills and updates

Install Node.js 22+ with npm for web guidance. The server resolves npm-cli.js from PATH or Review.Updates.NpmCli. It uses npm directly with install scripts disabled, in a separate versioned directory under %LOCALAPPDATA%/DesignReview/extensions (override Review.Updates.Directory). It does not modify global installations. The managed Modern Web Guidance CLI searches local guides using broad topic keywords and retrieves one relevant guide. A critique always receives the color, typography and css-layout guides, plus the best match for its prompt when that names a known topic. Each guide is limited to 8,000 characters. The guidance field lists the guides used. If unavailable, reviews continue with guidance marked unavailable. A review may precede the first background download.

Review.Extensions is an allowlist of trusted npm packages. Each entry specifies Package, Version (latest or an exact stable x.y.z) and AutoUpdate. Additional npm skills or plugins can be installed and updated this way. Only Modern Web Guidance has a built-in adapter for injecting guidance into reviews. Other package formats and automatic execution of arbitrary plugins are outside this implementation. The updater does not overwrite skill folders copied to other clients.

A hosted background worker checks for updates while the server runs. It checks at startup if the last check, including a failed one, is at least Review.Updates.IntervalHours old (default 24, maximum 8760), then waits until the next check is due. Check times are saved on disk, so restarts do not reset the schedule. Review.Updates.Enabled disables the worker when false. Manual refresh bypasses the interval and AutoUpdate flag, respects pinned versions and reports per-package results. A concurrent refresh may report Busy. Version directories are retained. The active pointer changes only after package metadata validation and, for Modern Web Guidance, a search and retrieval test. A failed download leaves the prior version active. Use update_extensions after restoring connectivity.

## Data and trust

Use with trusted local clients. A caller can request any image file readable by the server account. Captures, prior findings and optional instructions go to the selected provider and are subject to that service's retention and billing policies. Redact secrets before submitting. The MCP keeps no review database. Codex uses ephemeral threads and Copilot uses temporary session configuration. The updater persists packages, timestamps and version information. Review prompts are advice. Validate suggested edits, accessibility and behavior against the application.

## Validation

Run dotnet test -c Release for offline tests, including calls to a real server process over stdio. For a live check, run get_system_status, compare a clean checkout screenshot to one with an overlapping button, then pass the findings, both implementation states and original design to verify_fixes. Correct the overlap and shorten the label in the new capture. Expect Resolved for the overlap and Regression for the shortened label. Repeat with each harness you use. A cropped footer should be Unverifiable. Live calls consume provider usage.

