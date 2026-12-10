---
name: aeassist4-encounter-timeline
description: Create, generate, or edit AEAssist4 schema v4 boss encounter timelines (.encounter.json) from FFLogs logs, Lumina action lookups, or manual phase-graph specifications.
---

# AEAssist4 Encounter Timeline

Use this skill when creating or updating a boss encounter timeline (`*.encounter.json`) in AEAssist4 schema v4.

## CLI Resolution

Always resolve the validator CLI dynamically (never hardcode machine paths):

```powershell
$Cli = if ($env:AEASSIST4_TIMELINE_CLI) { $env:AEASSIST4_TIMELINE_CLI }
       elseif (Test-Path "./cli/AEAssist4.Timeline.Validator.dll") { "./cli/AEAssist4.Timeline.Validator.dll" }
       else { "./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll" }
```

## Workflow

### Option A: Generate from FFLogs Reports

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
- `--reports <code:fight,...>`: sample explicit FFLogs report/fight pairs instead of ranking search.
- `--cache-dir <dir>`: reuse cached FFLogs JSONL responses offline.
- `--lumina-json <path>` or `--lumina-dir <dir>`: resolve action names and damage types.
- `--credentials <path>`: FFLogs v2 OAuth credentials JSON (`clientId`, `clientSecret`).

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
