---
name: aeassist4-job-timeline
description: Export ACR capability manifests and generate or customize AEAssist4 schema v4 job timelines (.job.json) paired with encounter timelines.
---

# AEAssist4 Job Timeline

Use this skill to generate, inspect, or customize a job-specific timeline (`*.job.json`) bound to an encounter timeline (`*.encounter.json`) and a target ACR (`acrId`).

## CLI Resolution

Resolve the validator CLI in precedence order (`$env:AEASSIST4_TIMELINE_CLI` -> `aeassist4-skills.config.json` -> `%LocalAppData%\AEAssist4\timeline-cli.json` -> `./cli/AEAssist4.Timeline.Validator.dll` -> `./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll`):

```powershell
$LocalAppData = if ($env:LOCALAPPDATA) { $env:LOCALAPPDATA } else { [Environment]::GetFolderPath("LocalApplicationData") }
$CfgPaths = @($(if ($r = Get-Variable PSScriptRoot -ValueOnly -EA 0) { Join-Path (Split-Path -Parent $r) "aeassist4-skills.config.json" })) + @(
    "./aeassist4-skills.config.json", "$HOME\.claude\skills\aeassist4-skills.config.json", "$HOME\.agents\skills\aeassist4-skills.config.json",
    "$HOME\.gemini\antigravity\skills\aeassist4-skills.config.json", "$HOME\.cursor\skills\aeassist4-skills.config.json",
    $(if ($LocalAppData) { "$LocalAppData\AEAssist4\timeline-cli.json" })
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique
$Cfgs = @($CfgPaths | ForEach-Object { try { Get-Content $_ -Raw | ConvertFrom-Json } catch { $null } } | Where-Object { $_ })
$GetCfg = { param($k) $Cfgs | ForEach-Object { $p = $_.PSObject.Properties[$k]; if ($p -and $p.Value) { $p.Value } } }
$CliDll = @($env:AEASSIST4_TIMELINE_CLI) + @(& $GetCfg "cliDllPath") + @("./cli/AEAssist4.Timeline.Validator.dll", "Output\Tools\Timeline.Validator\AEAssist4.Timeline.Validator.dll") | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
$CliDir = if ($CliDll) { Split-Path -Parent $CliDll } else { $null }
$ScriptsDir = @(& $GetCfg "scriptsDir") + @("./scripts", ".agents\skills\scripts") | Where-Object { $_ -and (Test-Path (Join-Path $_ "render_timeline_html.py")) } | Select-Object -First 1
$CapabilitiesDir = @(& $GetCfg "capabilitiesDir") + @(if ($CliDir) { Join-Path $CliDir "..\capabilities" }) + @("./capabilities", "Output\Release\TimelineSkills\capabilities", "Output\Debug\TimelineSkills\capabilities") | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
```

## Workflow

### 1. Scan ACR Timeline API Docs & Capabilities

Never invent command names, command argument names/kinds, mutation keys, hotkey keys, action keys, facts, or gauge fields.

First, scan `<ACRDir>/timeline-api.md` (human/AI-readable reference with minimal `ITimelineScript` template, categorized commands with parameter specs and copy-paste `context.InvokeCommand(...)` snippets, facts for `context.TryGetFact(...)`, gauge fields, mutations, hotkeys, and action keys) and `<ACRDir>/timeline-api.json` located next to `<ACR>.dll` in the target ACR folder (e.g., `Output/Release/ACR/<Name>/timeline-api.md`). If not present yet, generate them or export capability manifests directly from the built ACR folder:

```powershell
# Generate timeline-api.md & timeline-api.json into each ACR folder (or --out-dir)
dotnet $CliDll export-api --acr-dir <ACRDir>

# Export machine-readable capability manifest JSON for L3/L4 validation
dotnet $CliDll export-capabilities --acr-dir <ACRDir> --out-dir ./capabilities
```

> Note: Pass `--acr-dir <path>` whenever invoking `export-api`, `export-capabilities`, `verify-acr`, or `validate --level=L5` from outside a repository root or a directory that has a sibling `ACR/` folder (for example, when running directly inside `TimelineSkills/cli/`).

### 2. Generate Initial `.job.json` (or Audit & Compose Strategy)

Use a built-in profile (`astrologian`, `bard`, `blackmage`, `machinist`, `paladin`, `sage`, `samurai`, `scholar`, `warrior`, `whitemage`) or a custom profile JSON path:

```powershell
dotnet $CliDll generate-job `
  --encounter-file <fight.encounter.json> `
  --profile bard `
  --out <fight.job.json> `
  [--job-casts <observed-burst-ms.json>]

# Or audit mechanics and expand a mechanicWindow-based strategy tree:
dotnet $CliDll audit-mechanics --encounter-file <fight.encounter.json> --out <audit.json>
dotnet $CliDll compose-job --encounter-file <fight.encounter.json> --strategy <strategy.json> --out <fight.job.json>
```

- `--job-casts <casts.json>` supplies a JSON array of observed burst cast timestamps (`long[]` ms) to align generated burst windows.
- `audit-mechanics` exports phase-local mechanic bindings from an encounter; `compose-job` expands `mechanicWindow` (`phaseId`, `actionId`, `occurrence?`, `anchor`: `start|impact`, `offsetMs?`, `widthMs`, `when?`) nodes into bounded `wait` windows, computes `encounterHash` and `evidence.bindings`, and lowers/validates the result.

`generate-job` automatically:
- Computes `encounterHash` matching `TimelineScheduleHash.Of(schedule)`
- Schedules `burstPlan.windows` (`allowed` vs `forbidden` hold-resume across downtime when burst count is preserved). Bursts are two-tier: `burstProfile.cycleMs` is the main 120s loop for every job (it aligns with party buffs), and the optional `burstProfile.minorCycleMs` adds one `mini-burst` window (`reason: "minor-cycle"`) between two main bursts for jobs that really do have a 60s mini burst (samurai, paladin, warrior). If a job's bursts are not true 60s loops, raising `minorCycleMs` is wrong — fix the profile instead.
- Schedules `mitigationPlan` across all phases & branches with shortest-path cooldown reachability and exclusivity-group checks
- Declares boolean `variables` and `rules` for unordered phase-pool convergence (e.g. `done_<phaseId>`)

### 3. Inspect the Plan

```powershell
dotnet $CliDll inspect `
  --encounter-file <fight.encounter.json> `
  --job-file <fight.job.json> `
  --profile bard
```

Review every `Uncovered` high-severity mechanic and CD margin column.

### 4. Validate & Deploy Before Use

```powershell
dotnet $CliDll validate `
  --level=all `
  --encounter <fight.encounter.json> `
  --job <fight.job.json> `
  --capabilities $CapabilitiesDir

# Deploy validated encounter + job + scripts[] to AEAssist4 Timelines/<repo>/ (with .bak backup)
dotnet $CliDll deploy --encounter <fight.encounter.json> --job <fight.job.json> --repo <repoId>
```

- When `--capabilities` is omitted, `validate` automatically searches `./capabilities`, `<cliDir>/capabilities`, and `<cliDir>/../capabilities` (or exports from `--acr-dir`).
- `--repo <id>` deploys to `Timelines/<id>/` (custom/author repository ID); `_baseline` is reserved for official baselines and requires `--allow-baseline`.
- Running `deploy --job <fight.job.json>` without `--encounter` (when the `.job.json` has no `territoryId`) deploys to `<TimelinesDir>/<repo>/jobs/default/<acrId>/<encounterId>.job.json`.

See [references/job-schema-v4.md](references/job-schema-v4.md) for the complete `.job.json` schema v4 reference.
