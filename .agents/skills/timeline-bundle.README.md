# AEAssist4 Timeline Skills

Portable user-facing skill bundle for creating, customizing, iterating on, visualizing, and verifying AEAssist4 schema v4 encounter timelines (`.encounter.json`) and job timelines (`.job.json`).

## Included Skills

| Skill | Purpose |
|---|---|
| `aeassist4-acr-author` | Create, build, verify, and publish external AEAssist4 combat routine packages (ACRs) via `ProjectReference` and `acr-repo.json` v1 repositories. |
| `aeassist4-encounter-timeline` | Create or update boss encounter timelines (`.encounter.json`) from FFLogs, Lumina data, or manual phase-graph authoring. |
| `aeassist4-job-timeline` | Export ACR capability manifests and generate job timelines (`.job.json`) with burst hold/resume and shortest-path mitigation plans. |
| `aeassist4-timeline-iterate` | Inspect, visualize (HTML Gantt), merge/patch across encounter updates, lock manual overrides, and write reactive rules/scripts. |
| `aeassist4-timeline-verify` | Run the 5-level verification gate (`L1`–`L5`: schema, phase graph, capability/CD deduction, C# script sandbox/perf, multi-path offline simulation) before deploying to AEAssist4. |

## Bundle Layout

When packaged (`TimelineSkills/`), the folder contains:

```text
TimelineSkills/
  README.md
  install-skills.bat                   # Windows one-click skill & config installer
  install-skills.ps1                   # Cross-target skill installer (Claude/Antigravity/Codex/Cursor)
  open-studio.bat                      # Windows launcher for Local Timeline Studio (http://127.0.0.1:<port>/)
  aeassist4-acr-author/
  aeassist4-encounter-timeline/
  aeassist4-job-timeline/
  aeassist4-timeline-iterate/
  aeassist4-timeline-verify/
  scripts/
    render_timeline_html.py
  cli/
    AEAssist4.Timeline.Validator.dll   # Offline generator, inspector, studio server, capability exporter, deployer & L1-L5 validator
    # ...only the assemblies the CLI actually loads at runtime (~28 MB after pruning; Roslyn comes from ../Core)
  job-profiles/                        # Default burst & mitigation profiles (bard, machinist, warrior, whitemage)
  capabilities/                        # Exported ACR capability manifests (acr-capabilities.<acrId>.json)
```

`cli/` ships only what every entry point can reach. `tools/package-timeline-skills.ps1` copies the
`Output/<Config>/Tools/Timeline.Validator` build output (a framework-dependent `net10.0-windows`
build: no .NET runtime is bundled, the user machine's .NET 10 install is used) minus a short drop list:
`TerraFX.Interop.Windows` (D3D11/COM, the single largest file), `0Harmony`, `Iced`,
`BCnEncoder`, `Reloaded.*`, `HexaGen.Runtime`, `ModelContextProtocol.Core`,
`Microsoft.Extensions.AI.Abstractions`, `System.Reactive`, `Microsoft.Extensions.ObjectPool`,
`Dalamud.Bindings.ImPlot`, `Dalamud.Bindings.ImGuizmo`, and `Microsoft.CodeAnalysis*.dll`. Those are host-side engine/plugin
dependencies the CLI never touches, but they land in the build output because
`AEAssist4.csproj` references them (as `Private="false"` runtime-shared assemblies) and the
validator sets `CopyLocalLockFileAssemblies=true`.

Roslyn (`Microsoft.CodeAnalysis.dll`, `Microsoft.CodeAnalysis.CSharp.dll`, ~9.6 MB) is not copied:
the bundle sits next to the Core's `timeline-scripting` module, and
`acr/tools/AEAssist4.Timeline.Validator/SharedAssemblyResolver.cs` resolves those two assemblies from
`../Core` at run time (C# timeline scripts still compile through the same Roslyn version as the game).

Keep `FFXIVClientStructs.dll` and `Dalamud.dll` / `Lumina*.dll` / `Dalamud.Bindings.ImGui.dll`:
`verify-acr`, `export-api`/`export-capabilities` and `validate --level=L5` with an `--acr-dir`
all load ACR packages, which puts the ACR's own `Dalamud`-typed code path into play. Deleting
`FFXIVClientStructs.dll` (or `InteropGenerator.Runtime.dll`) makes L5 fail with
`L5-INTERPRETER-REJECTED` (empty trajectory) even though L1-L4 still "pass". The packaging
script's `-SkipSmoke` switch disables the post-copy smoke test otherwise run against the packaged
`cli/` (L1-L5 with an ACR, `verify-acr`, and the Studio server).

## Quick Setup (One-Click Installer)

Double-click `install-skills.bat` on Windows (or run `install-skills.ps1` directly) to install the `aeassist4-*` skills, verify `.NET 10` runtime availability, write `aeassist4-skills.config.json` into each agent's skills root, and populate `%LocalAppData%\AEAssist4\timeline-cli.json`:

```powershell
# Auto-detect installed agents (Claude / Codex / Antigravity / Cursor) and XIVLauncher Timelines/
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-skills.ps1

# Or target a specific agent, workspace, or skill subset (-IncludeAcrAuthor defaults to $true)
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-skills.ps1 -Target claude -NoPause
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-skills.ps1 -Target all -ProjectDir C:\Path\To\Workspace -TimelinesDir D:\FFXIV\Timelines -IncludeAcrAuthor:$false
```

Then configure FFLogs OAuth credentials once (saved to `%LocalAppData%\AEAssist4\timeline-cli.json`):

```powershell
dotnet ./cli/AEAssist4.Timeline.Validator.dll init --client-id <id> --client-secret <secret> --realm cn
dotnet ./cli/AEAssist4.Timeline.Validator.dll init --show
```

## Manual Installation (Single Skill or Full Bundle)

You can also manually copy individual `aeassist4-*` skill directories into your agent's skills directory:

- **Claude Code**: copy `aeassist4-*` to `~/.claude/skills/` or `<project>/.claude/skills/`.
- **Antigravity / Codex / Gemini CLI / Cursor**: copy `aeassist4-*` to `~/.agents/skills/`, `~/.gemini/antigravity/skills/`, `~/.cursor/skills/`, or `<workspace>/.agents/skills/`.
- **OpenAgent / Generic Agent**: point the agent's skill loader at this directory or copy the folders into its configured skills path.

### CLI Discovery

All skills resolve the offline validator CLI using the following precedence (no hardcoded paths):

1. `$env:AEASSIST4_TIMELINE_CLI` (PowerShell) / `$AEASSIST4_TIMELINE_CLI` (POSIX) if set to the path of `AEAssist4.Timeline.Validator.dll`
2. `aeassist4-skills.config.json` (`cliDllPath` written by `install-skills.ps1` next to the installed skills)
3. `%LocalAppData%\AEAssist4\timeline-cli.json` (`cliDllPath` in the user config)
4. `./cli/AEAssist4.Timeline.Validator.dll` (when running from the packaged `TimelineSkills/` root)
5. `./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll` (when running from an AEAssist4 repository root)

To set the environment variable explicitly in PowerShell:

```powershell
$env:AEASSIST4_TIMELINE_CLI = (Resolve-Path ./cli/AEAssist4.Timeline.Validator.dll).Path
```

## Deploying Timelines to AEAssist4

In OSS-packaged runtimes, `TimelineSkills/` sits directly beside `Core/` and `Timelines/` under the Loader directory. When launched from `<LoaderDir>/TimelineSkills/` (via `open-studio.bat` or the in-game **Open Timeline Studio** button), `Timeline.Validator` and Studio automatically detect `<LoaderDir>/Timelines/` and `<LoaderDir>/ACR/` without requiring manual `--timelines-dir` configuration (falling back to `%AppData%/XIVLauncherCN/pluginConfigs/AEAssist4/Timelines` only when no Loader-relative runtime root is detected).

Use the `deploy` subcommand to validate and install timelines into your AEAssist4 `Timelines/` directory (creating `.bak.<timestamp>` backups before overwriting):

```powershell
dotnet ./cli/AEAssist4.Timeline.Validator.dll deploy --encounter <fight.encounter.json> --job <fight.job.json>
```

> Note: When running `export-capabilities`, `export-api`, `verify-acr`, or `validate --level=L5` from a standalone `TimelineSkills/cli/` folder without an adjacent `ACR/` directory, pass `--acr-dir <path>` explicitly.

Target paths created automatically:

- Encounter timeline: `<TimelinesDir>/encounters/<territoryId|default>/<encounterId>.encounter.json`
- Job timeline (plus referenced `scripts[]` `.cs` files): `<TimelinesDir>/jobs/<territoryId|default>/<acrId>/<encounterId>.job.json` (running `deploy --job <fight.job.json>` without `--encounter` and without `territoryId` targets `<TimelinesDir>/jobs/default/<acrId>/`)

## Local Timeline Studio (Interactive Web Editor)

Launch the built-in loopback HTTP Studio (`http://127.0.0.1:<port>/`, zero external CDN dependencies) by double-clicking `open-studio.bat` or running:

```powershell
dotnet ./cli/AEAssist4.Timeline.Validator.dll studio
dotnet ./cli/AEAssist4.Timeline.Validator.dll studio --encounter <fight.encounter.json> --job <fight.job.json>
```

Options: `--encounter <path>`, `--job <path>`, `--timelines-dir <dir>`, `--acr-dir <dir>`, `--capabilities-dir <dir>`, `--job-profiles-dir <dir>`, `--port <int>`, `--no-open`.

Studio supports 5-lane Gantt visualization (plus a Transitions lane in encounter mode and a C# Scripts strip), 100ms drag-snap timing adjustments (`origin: "manual"`), node locking/annotations, C# `scripts[]` live editing, L1–L5 validation, AI modification prompt generation, in-place save (with `.bak.<timestamp>` backups), and one-click deploy to AEAssist4 `Timelines/`.

## Interactive Gantt Visualization (Static HTML)

Requires Python 3 (standard library only, no third-party packages):

```powershell
python ./scripts/render_timeline_html.py --encounter <fight.encounter.json> --job <fight.job.json> --out <timeline.html>
```
