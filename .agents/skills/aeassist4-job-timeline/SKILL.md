---
name: aeassist4-job-timeline
description: Export ACR capability manifests and generate or customize AEAssist4 schema v4 job timelines (.job.json) paired with encounter timelines.
---

# AEAssist4 Job Timeline

Use this skill to generate, inspect, or customize a job-specific timeline (`*.job.json`) bound to an encounter timeline (`*.encounter.json`) and a target ACR (`acrId`).

## CLI Resolution

Resolve the validator CLI in precedence order (`$env:AEASSIST4_TIMELINE_CLI` -> `aeassist4-skills.config.json` -> `%LocalAppData%\AEAssist4\timeline-cli.json` -> `./cli/AEAssist4.Timeline.Validator.dll` -> `./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll`):

```powershell
$SkillsCfg = Get-Content (Join-Path $PSScriptRoot "..\aeassist4-skills.config.json") -ErrorAction SilentlyContinue | ConvertFrom-Json
$UserCfgPath = Join-Path ([Environment]::GetFolderPath("LocalApplicationData")) "AEAssist4\timeline-cli.json"
$UserCfg = Get-Content $UserCfgPath -ErrorAction SilentlyContinue | ConvertFrom-Json
$Cli = @($env:AEASSIST4_TIMELINE_CLI, $SkillsCfg.cliDllPath, $UserCfg.cliDllPath, "./cli/AEAssist4.Timeline.Validator.dll", "./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll") |
       Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
```

## Workflow

### 1. Scan ACR Timeline API Docs & Capabilities

Never invent command names, command argument names/kinds, mutation keys, hotkey keys, action keys, facts, or gauge fields.

First, scan `<ACRDir>/timeline-api.md` (human/AI-readable reference with minimal `ITimelineScript` template, categorized commands with parameter specs and copy-paste `context.InvokeCommand(...)` snippets, facts for `context.TryGetFact(...)`, gauge fields, mutations, hotkeys, and action keys) and `<ACRDir>/timeline-api.json` located next to `<ACR>.dll` in the target ACR folder (e.g., `Output/Release/ACR/<Name>/timeline-api.md`). If not present yet, generate them or export capability manifests directly from the built ACR folder:

```powershell
# Generate timeline-api.md & timeline-api.json into each ACR folder (or --out-dir)
dotnet $Cli export-api --acr-dir <ACRDir>

# Export machine-readable capability manifest JSON for L3/L4 validation
dotnet $Cli export-capabilities --out-dir ./capabilities
```

### 2. Generate Initial `.job.json`

Use a built-in profile (`bard`, `machinist`, `warrior`, `whitemage`) or a custom profile JSON path:

```powershell
dotnet $Cli generate-job `
  --encounter-file <fight.encounter.json> `
  --profile bard `
  --out <fight.job.json>
```

The generator automatically:
- Computes `encounterHash` matching `TimelineScheduleHash.Of(schedule)`
- Schedules `burstPlan.windows` (`allowed` vs `forbidden` hold-resume across downtime when burst count is preserved)
- Schedules `mitigationPlan` across all phases & branches with shortest-path cooldown reachability and exclusivity-group checks
- Declares boolean `variables` and `rules` for unordered phase-pool convergence (e.g. `done_<phaseId>`)

### 3. Inspect the Plan

```powershell
dotnet $Cli inspect `
  --encounter-file <fight.encounter.json> `
  --job-file <fight.job.json> `
  --profile bard
```

Review every `Uncovered` high-severity mechanic and CD margin column.

### 4. Validate & Deploy Before Use

```powershell
dotnet $Cli validate `
  --level=all `
  --encounter <fight.encounter.json> `
  --job <fight.job.json> `
  --capabilities ./capabilities

# Deploy validated encounter + job + scripts[] to AEAssist4 Timelines/ (with .bak backup)
dotnet $Cli deploy --encounter <fight.encounter.json> --job <fight.job.json>
```

See [references/job-schema-v4.md](references/job-schema-v4.md) for the complete `.job.json` schema v4 reference.
