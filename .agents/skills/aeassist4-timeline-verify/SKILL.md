---
name: aeassist4-timeline-verify
description: Run AEAssist4's five-level timeline verification suite (L1 schema/fingerprints, L2 phase graph/lowering, L3 ACR capability binding/CD deduction, L4 C# script sandbox/performance gate, L5 multi-path offline simulation) and inspect JSON reports.
---

# AEAssist4 Timeline Verify

Use this skill to verify any `.encounter.json`, `.job.json`, or unified timeline JSON before deploying or shipping changes.

## CLI Resolution

Resolve the validator CLI in precedence order (`$env:AEASSIST4_TIMELINE_CLI` -> `aeassist4-skills.config.json` -> `%LocalAppData%\AEAssist4\timeline-cli.json` -> `./cli/AEAssist4.Timeline.Validator.dll` -> `./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll`):

```powershell
$SkillsCfg = Get-Content (Join-Path $PSScriptRoot "..\aeassist4-skills.config.json") -ErrorAction SilentlyContinue | ConvertFrom-Json
$UserCfgPath = Join-Path ([Environment]::GetFolderPath("LocalApplicationData")) "AEAssist4\timeline-cli.json"
$UserCfg = Get-Content $UserCfgPath -ErrorAction SilentlyContinue | ConvertFrom-Json
$Cli = @($env:AEASSIST4_TIMELINE_CLI, $SkillsCfg.cliDllPath, $UserCfg.cliDllPath, "./cli/AEAssist4.Timeline.Validator.dll", "./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll") |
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
dotnet $Cli validate `
  --level=all `
  --encounter <fight.encounter.json> `
  --job <fight.job.json> `
  --capabilities ./capabilities `
  --json validation-report.json
```

### Targeted Level Checks

```powershell
# Structure & fingerprint only
dotnet $Cli validate --level=L1 --encounter <fight.encounter.json> --job <fight.job.json>

# Phase graph & lowering (encounter-only or paired)
dotnet $Cli validate --level=L2 --encounter <fight.encounter.json>

# Capability binding & static CD deduction (with explicit capability manifest)
dotnet $Cli validate --level=L3 --encounter <fight.encounter.json> --job <fight.job.json> --capabilities ./capabilities/acr-capabilities.ai.bard.json

# Sandboxed C# script security, frame budget (<0.2ms), and ALC unload verification
dotnet $Cli validate --level=L4 --encounter <fight.encounter.json> --job <fight.job.json> --capabilities ./capabilities/acr-capabilities.ai.bard.json

# Multi-path simulation against built ACRs
dotnet $Cli validate --level=L5 --encounter <fight.encounter.json> --job <fight.job.json> --acr-dir ./ACR
```

### Deploy After Passing Validation

```powershell
dotnet $Cli deploy --encounter <fight.encounter.json> --job <fight.job.json>
```

### Legacy CI Directory Mode (Preserved)

```powershell
dotnet $Cli --dir <schedules-dir>
dotnet $Cli --file <timeline.json>
```

## Exit Codes

- `0`: All error-level checks passed (warnings may still be present).
- `1`: One or more error-level checks failed.
- `2`: Invalid CLI arguments, missing files, or missing directories.
