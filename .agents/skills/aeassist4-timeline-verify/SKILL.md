---
name: aeassist4-timeline-verify
description: Run AEAssist4's five-level timeline verification suite (L1 schema/fingerprints, L2 phase graph/lowering, L3 ACR capability binding/CD deduction, L4 C# script sandbox/performance gate, L5 multi-path offline simulation) and inspect JSON reports.
---

# AEAssist4 Timeline Verify

Use this skill to verify any `.encounter.json`, `.job.json`, or unified timeline JSON before deploying or shipping changes.

## CLI Resolution

Resolve the validator CLI in precedence order (`$env:AEASSIST4_TIMELINE_CLI` -> `aeassist4-skills.config.json` -> `%LocalAppData%\AEAssist4\timeline-cli.json` -> `./cli/AEAssist4.Timeline.Validator.dll` -> `./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll`):

```powershell
$CfgRoots = @()
if (-not [string]::IsNullOrEmpty($PSScriptRoot)) {
    $CfgRoots += (Join-Path (Split-Path -Parent $PSScriptRoot) "aeassist4-skills.config.json")
}
$CfgRoots += @(
    "./aeassist4-skills.config.json",
    (Join-Path $HOME ".claude\skills\aeassist4-skills.config.json"),
    (Join-Path $HOME ".agents\skills\aeassist4-skills.config.json"),
    (Join-Path $HOME ".gemini\antigravity\skills\aeassist4-skills.config.json"),
    (Join-Path $HOME ".cursor\skills\aeassist4-skills.config.json")
)
$LocalAppData = if ($env:LOCALAPPDATA) { $env:LOCALAPPDATA } else { [Environment]::GetFolderPath("LocalApplicationData") }
if ($LocalAppData) { $CfgRoots += (Join-Path $LocalAppData "AEAssist4\timeline-cli.json") }

$Cfgs = @($CfgRoots | Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique | ForEach-Object {
    try { Get-Content $_ -Raw -ErrorAction Stop | ConvertFrom-Json } catch { $null }
} | Where-Object { $_ })
$GetCfg = { param($Key) $Cfgs | ForEach-Object { $p = $_.PSObject.Properties[$Key]; if ($p -and $p.Value) { $p.Value } } }

$CliDll = @($env:AEASSIST4_TIMELINE_CLI) + @(& $GetCfg "cliDllPath") + @("./cli/AEAssist4.Timeline.Validator.dll", "Output\Tools\Timeline.Validator\AEAssist4.Timeline.Validator.dll") |
          Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
$CliDir = if ($CliDll) { Split-Path -Parent $CliDll } else { $null }
$ScriptsDir = @(& $GetCfg "scriptsDir") + @("./scripts", ".agents\skills\scripts") |
              Where-Object { $_ -and (Test-Path (Join-Path $_ "render_timeline_html.py")) } | Select-Object -First 1
$CapabilitiesDir = @(& $GetCfg "capabilitiesDir") + @(if ($CliDir) { Join-Path $CliDir "..\capabilities" }) + @("./capabilities", "Output\Release\TimelineSkills\capabilities", "Output\Debug\TimelineSkills\capabilities") |
                   Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
```

## Five-Level Verification Standard

| Level | Scope | What It Catches |
|---|---|---|
| **L1** | Structure & Fingerprints | Invalid schema v4 fields, unknown top-level keys, out-of-order intervals, `encounterHash` / `encounterId` mismatch. |
| **L2** | Phase Graph & Lowering | Unreachable dead phases, inescapable phase cycles, duplicate sibling transitions, overlapping `syncPoints`, `TimelineJobLowering` errors, infinite loops without `wait`/`delay`, `TimelineLimits` (`1024/1024/64`) overflow. |
| **L3** | Capability Binding & Static CD | Misspelled/undeclared `command`, `mutationKey`, `hotkeyKey`, `actionKey`, `fact`, `jobGauge`; shortest-path cooldown conflicts across branches and reentrant pools; potion CD conflicts; `damageType` / `effectiveAgainst` mismatch; severe burst vs downtime overlap (warning). |
| **L4** | Script Security & Performance | Compiles `.job.json` `scripts[]` `.cs` files via Roslyn (`TimelineScriptSecurityAnalyzer`), verifies zero forbidden APIs (`unsafe`/`System.IO`/`System.Net`/`System.Reflection`/`System.Threading`/`DllImport`), feeds 200 synthetic frames (`< 0.2ms` avg, zero exceptions), and asserts `WeakReference` ALC unloadability. |
| **L5** | Multi-path Offline Simulation | Runs `SimulatedCombatWorld` + `EncounterPhaseTracker` + `TimelineInterpreter` + real ACR across fast-kill, slow-kill, branch/pool permutations, and `±300ms` perturbations. Catches runtime rejections, stuck `wait` nodes, missed/rejected mitigations, burst-control violations, and catastrophic DPS regression vs baseline. |

## Commands

### Full Verification (`L1` + `L2` + `L3` + `L4` + `L5`)

```powershell
dotnet $CliDll validate `
  --level=all `
  --encounter <fight.encounter.json> `
  --job <fight.job.json> `
  --capabilities $CapabilitiesDir `
  --json validation-report.json
```

When `--capabilities` is omitted, `validate` automatically searches `./capabilities`, `<cliDir>/capabilities`, and `<cliDir>/../capabilities` (or exports from `--acr-dir`).

### Targeted Level Checks & Flags

`--level` accepts `L1`, `L2`, `L3`, `L4`, `L5`, `all`, or comma-separated lists (e.g., `--level=L1,L2,L3`). Running `L2`–`L5` always runs `L1` first to parse the schedule and lowered root.

```powershell
# Structure & fingerprint only (also accepts --file <path> for single-file validate)
dotnet $CliDll validate --level=L1 --encounter <fight.encounter.json> --job <fight.job.json>
dotnet $CliDll validate --level=L1 --file <fight.encounter.json>

# Phase graph & lowering (encounter-only or paired)
dotnet $CliDll validate --level=L2 --encounter <fight.encounter.json>

# Comma-separated levels with explicit job profile for L3 burst/mitigation checks
dotnet $CliDll validate --level=L1,L2,L3 --encounter <fight.encounter.json> --job <fight.job.json> --profile <name|path> --capabilities (Join-Path $CapabilitiesDir "acr-capabilities.ai.bard.json")

# Sandboxed C# script security, frame budget (<0.2ms), and ALC unload verification
dotnet $CliDll validate --level=L4 --encounter <fight.encounter.json> --job <fight.job.json> --capabilities (Join-Path $CapabilitiesDir "acr-capabilities.ai.bard.json")

# Multi-path simulation against built ACRs
dotnet $CliDll validate --level=L5 --encounter <fight.encounter.json> --job <fight.job.json> --acr-dir ./ACR
```

Additional `validate` flags:
- `--file <path>`: single-file shorthand (`.encounter.json` routes to `--encounter`; other JSON files route to `--job`).
- `--profile <name|path>`: optional built-in profile name or JSON path used by `L3` validation.
- `--acr-dir <dir>`: explicit ACR root directory (required for `L5` or capability fallback when running outside a repo/root `ACR` folder).
- `--json <report.json>`: writes the structured `ValidationReport` JSON.

### Deploy After Passing Validation

```powershell
dotnet $CliDll deploy --encounter <fight.encounter.json> --job <fight.job.json>
```

### Legacy CI Directory Mode (Preserved)

```powershell
dotnet $CliDll --dir <schedules-dir>
dotnet $CliDll --file <timeline.json>
```

## `--json` Report Schema (`ValidationReport`)

```json
{
  "schemaVersion": 1,
  "passed": true,
  "encounterPath": "<path>",
  "jobPath": "<path>",
  "acrId": "ai.bard",
  "levels": [
    {
      "level": "L1",
      "passed": true,
      "errorCount": 0,
      "warningCount": 0,
      "findings": []
    }
  ],
  "findings": [
    {
      "level": "l3",
      "severity": "warning",
      "code": "...",
      "message": "...",
      "location": "..."
    }
  ],
  "metrics": {
    "l4AvgFrameMs": 0.012
  },
  "summary": "PASS levels=[L1,L2,L3,L4,L5] errors=0 warnings=0"
}
```

- `encounterPath`, `jobPath`, `acrId`, `metrics`, and `findings[].location` are omitted when `null` (and `metrics` is populated when `L4`/`L5` emit numeric metrics).
- `findings[].level` (`"l1"`..`"l5"`) and `findings[].severity` (`"info"|"warning"|"error"`) are camelCase enum strings; `levels[].level` is `"L1"`..`"L5"`.

## Exit Codes

- `0`: All error-level checks passed (warnings may still be present).
- `1`: One or more error-level checks failed.
- `2`: Invalid CLI arguments, missing files, or missing directories.
