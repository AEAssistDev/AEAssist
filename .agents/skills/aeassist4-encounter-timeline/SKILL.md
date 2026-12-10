---
name: aeassist4-encounter-timeline
description: Create, generate, or edit AEAssist4 schema v4 boss encounter timelines (.encounter.json) from FFLogs logs, Lumina action lookups, or manual phase-graph specifications.
---

# AEAssist4 Encounter Timeline

Use this skill when creating or updating a boss encounter timeline (`*.encounter.json`) in AEAssist4 schema v4.

## CLI Resolution

Always resolve the validator CLI dynamically (never hardcode machine paths):

1. `$env:AEASSIST4_TIMELINE_CLI`
2. `aeassist4-skills.config.json` (`cliDllPath` in the installed skills root)
3. `%LocalAppData%\AEAssist4\timeline-cli.json` (`cliDllPath` in user config)
4. `./cli/AEAssist4.Timeline.Validator.dll`
5. `./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll`

```powershell
$SkillsCfg = Get-Content (Join-Path $PSScriptRoot "..\aeassist4-skills.config.json") -ErrorAction SilentlyContinue | ConvertFrom-Json
$UserCfgPath = Join-Path ([Environment]::GetFolderPath("LocalApplicationData")) "AEAssist4\timeline-cli.json"
$UserCfg = Get-Content $UserCfgPath -ErrorAction SilentlyContinue | ConvertFrom-Json
$Cli = @($env:AEASSIST4_TIMELINE_CLI, $SkillsCfg.cliDllPath, $UserCfg.cliDllPath, "./cli/AEAssist4.Timeline.Validator.dll", "./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll") |
       Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
```

## One-Time FFLogs Setup

Save FFLogs OAuth credentials once via `init` (stored in `%LocalAppData%\AEAssist4\timeline-cli.json`, or pass `--credentials` / `FFLOGS_CLIENT_ID` + `FFLOGS_CLIENT_SECRET`):

```powershell
dotnet $Cli init --client-id <id> --client-secret <secret> --realm cn
dotnet $Cli init --show
```

## Workflow

### Option A: Generate from FFLogs URLs or Encounter ID

You can paste full FFLogs report URLs directly (supports `www.fflogs.com`, `cn.fflogs.com`, `ja.fflogs.com`, `?fight=<id>`, `#fight=<id>`, or `code:fightId`; `cn.` URLs auto-infer `--realm cn`):

```powershell
dotnet $Cli generate-encounter `
  --reports "https://cn.fflogs.com/reports/abc123#fight=4,https://cn.fflogs.com/reports/xyz987?fight=12" `
  --id <encounter-id> `
  --title "<Encounter Title>" `
  --territory-id <uint> `
  --out <encounter-id>.encounter.json
```

Or sample by FFLogs encounter ranking ID:

```powershell
dotnet $Cli generate-encounter `
  --encounter <fflogs-encounter-id> `
  --realm cn `
  --id <encounter-id> `
  --title "<Encounter Title>" `
  --territory-id <uint> `
  --out <encounter-id>.encounter.json
```

Useful options:
- `--reports <url|code:fight,...>`: sample explicit FFLogs report URLs or `code:fightId` pairs instead of ranking search.
- `--cache-dir <dir>`: reuse cached FFLogs JSONL responses offline.
- `--lumina-json <path>` or `--lumina-dir <dir>`: resolve action names and damage types.
- `--credentials <path>`: override saved `timeline-cli.json` credentials with a JSON file (`clientId`, `clientSecret`).

### Option B: Author or Edit Manually

1. Read [references/encounter-schema-v4.md](references/encounter-schema-v4.md) for the exact schema v4 whitelist, `phaseGraph` triggers, `events[]`, `windows[]`, `targets[]`, and `dotBlacklist[]`.
2. Model boss phase transitions explicitly using `schedule.phaseGraph` (`initialPhaseId`, `phases[]`, `transitions[]`, `syncPoints[]`) instead of flattening conditional phases into fixed timestamps.
3. Mark potentially skipped tail mechanics with `"skippable": true`.
4. Never put job-specific actions, `burstWindows`, or mitigation commands into `.encounter.json` — those belong in `.job.json`.

## Inspect & Verify

After creating or editing the encounter file:

```powershell
dotnet $Cli inspect --encounter-file <encounter-id>.encounter.json
dotnet $Cli validate --level=L2 --encounter <encounter-id>.encounter.json
```

Ensure there are:
- Zero schema or interval ordering errors (`L1`).
- Zero unreachable phases, inescapable cycles, duplicate sibling triggers, or overlapping `syncPoints` (`L2`).
