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

## One-Time FFLogs Setup

Save FFLogs OAuth credentials once via `init` (stored in `%LocalAppData%\AEAssist4\timeline-cli.json`, or pass `--credentials` / `FFLOGS_CLIENT_ID` + `FFLOGS_CLIENT_SECRET`):

```powershell
dotnet $CliDll init --client-id <id> --client-secret <secret> --realm cn
dotnet $CliDll init --show
```

## Workflow

### Option A: Analyze + AI phase spec + Compose (preferred)

Phase segmentation is a judgment call about what the fight actually contains, so it is **yours to author**, not a script's. The CLI keeps the mechanical half only:

```powershell
# 1. mechanical analysis: normalize logs, drop pets/mirrors/auto-attacks/FFLogs synthetic ids
#    (500000 combined DoTs, >= 1000000), collect boss HP samples,
#    phase candidates and the merged event sequence
dotnet $CliDll analyze-encounter `
  --encounter <fflogs-encounter-id> --realm cn `
  --cache-dir artifacts/timeline-gen/cache `
  --id <encounter-id> --title "<Encounter Title>" --territory-id <uint> `
  --lumina-json <lumina.json> `
  [--names specs/<category>/<encounter-id>.names.json] `
  --out artifacts/timeline-gen/analysis/<encounter-id>.analysis.json

# 2. YOU write specs/<category>/<encounter-id>.phases.json (schema below)
#    and, only when a mechanic has no game-data name, <encounter-id>.names.json

# 3. mechanical compose: split events per fight at each phase boundary, re-anchor offsets
#    to the new phase, recompose sync points/windows, run L1+L2 before writing
dotnet $CliDll compose-encounter `
  --analysis artifacts/timeline-gen/analysis/<encounter-id>.analysis.json `
  --phase-spec specs/<category>/<encounter-id>.phases.json `
  --out <encounter-id>.encounter.json
```

`analyze-encounter` accepts the same sampling options as `generate-encounter` (`--encounter`, `--reports`, `--realm`, `--cache-dir`, `--lumina-json`/`--lumina-dir`, `--credentials`). `--names` takes an optional author-written name override map (`{"11475": "家长会·风", "_source": "evidence"}`) that replaces the `unknown_<hex>` placeholders FFLogs emits for abilities the game's Action sheet does not contain — never invent a name, only fill one you can source from a hand-written timeline, a guide, or the fight's own act structure. It reports `events`, `bosses`, `candidates` and `unresolved` counts; candidates are hints (`boss-hp-depleted`, `ability-cast`, `untargetable`), never a finished phase list.

Rules for the phase spec you author:

- Anchor each phase on **the opening cast of the new boss/add set**, and use that same cast as the previous phase's transition trigger. Entering a phase resets the phase clock at runtime, so this keeps timeline offsets and the transition instant on one clock.
- `start` may be `{actionId, occurrence}` or `{atMs, toleranceMs}`; `atMs` snaps to the nearest existing event within tolerance (default 5000 ms), so do not hand-tune timestamps.
- Give every phase a `rationale` explaining *why* the content belongs there (HP gates, boss swaps, untargetable transitions, fixed-time phases). Write it for the next editor, not for the machine.
- The first phase may omit `start` (anchor 0). Phase order = array order, `phases[0]` is `initialPhaseId`.
- Where logs disagree about which phase an event belongs to, compose keeps the majority assignment and records `straddling-phase-boundary` in `unresolved`; mention it to the user instead of silently accepting it.

```json
{
  "schemaVersion": 1,
  "encounterId": "uwu",
  "title": "究极神兵绝境战",
  "author": "aeassist4-encounter-timeline skill",
  "notes": "整体划分依据",
  "phases": [
    { "id": "p1", "name": "P1", "rationale": "…",
      "transitions": [ { "to": "p2", "trigger": { "kind": "ability-cast", "actionId": 11103, "bnpcNameId": 8730 }, "priority": 0 } ] },
    { "id": "p2", "name": "P2", "rationale": "…",
      "start": { "actionId": 11103, "occurrence": 1 },
      "transitions": [ { "to": "p3", "trigger": { "kind": "ability-cast", "actionId": 11517, "bnpcNameId": 8727 } } ] }
  ]
}
```

Trigger kinds: `ability-cast` / `action-effect` (`actionId`, optional `bnpcNameId` to disambiguate the caster, optional `occurrence` for "the Nth cast"), `hp-below` (`hpPercent`), `targetable-changed` (`targetable`), `actor-spawn` (`bnpcNameId`), `time` (`atMs`), `voice-line` (`text`), `variable` (`name`/`value`), plus `any` / `all` with `children[]`; max nesting depth 16. Prefer `bnpcNameId` on `hp-below` — the boss-only default matches any hostile entity, so a small add reaching the same percentage would flip the phase early.

`trigger.occurrence` (1–64, default 1) counts casts of that action since entering the current phase; use it when one ability reappears throughout the fight but only one instance marks the boundary — e.g. UCoB enters P3 on `9917` cast #2 and P4 on `9942` cast #4. The composer adds a `time` backstop (`any[cast, time(targetAnchor + 5s)]`) for any `occurrence > 1` transition so a missed observation cannot strand the state machine in the old phase; verify the backstop lands *after* the intended cast before shipping.

#### One duty split across several FFLogs encounters

FFLogs sometimes splits a single duty into consecutive encounters (e.g. M12S is `104` Lindwurm then `105` Lindwurm II). Run Option A once per segment, then merge mechanically:

```powershell
python acr/config/timelines/tools/merge-encounter-parts.py `
  --part composed/m12s.encounter.json --part composed/m12s-p2.encounter.json `
  --link-action 46376 --restart-action 46376 `
  --out composed/m12s.merged.encounter.json
```

- Do **not** offset the later segment's events by the earlier segment's length: the runtime zeroes the phase clock on every phase entry, so offsets inside a phase are always relative to that phase's own anchor. Only `schedule.segments` moves by the earlier `lengthMs`.
- Anchor each later segment on its own opening cast (compose `start`), never on segment offset 0 — the first seconds of a segment are usually adds walking in with no damage mechanics.
- `--link-action` wires "finish segment 1 → segment 2". `--restart-action` (usually the same ability) also wires the **initial** phase to segment 2's first phase, which covers the checkpoint case: wiping inside segment 2 restarts the fight at segment 2, and the phase graph must be able to jump straight there instead of waiting for a segment-1 trigger that will never come.
- Re-run `validate --level=all` on the merged document; the merged `lengthMs` is the sum of segment durations.


### Option B: Generate without phases from FFLogs URLs or Encounter ID

Use `generate-encounter` only for fights that genuinely have no phase structure; it flattens every event into `phases[0]`. It accepts full FFLogs report URLs directly (supports `www.fflogs.com`, `cn.fflogs.com`, `ja.fflogs.com`, `?fight=<id>`, `#fight=<id>`, or `code:fightId`; `cn.` URLs auto-infer `--realm cn`):

```powershell
dotnet $CliDll generate-encounter `
  --reports "https://cn.fflogs.com/reports/abc123#fight=4,https://cn.fflogs.com/reports/xyz987?fight=12" `
  --id <encounter-id> `
  --title "<Encounter Title>" `
  --territory-id <uint> `
  --out <encounter-id>.encounter.json
```

Or sample by FFLogs encounter ranking ID:

```powershell
dotnet $CliDll generate-encounter `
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

### Option C: Author or Edit Manually

1. Read [references/encounter-schema-v4.md](references/encounter-schema-v4.md) for the exact schema v4 whitelist, `phaseGraph` triggers, `events[]`, `windows[]`, `targets[]`, and `dotBlacklist[]`.
2. Model boss phase transitions explicitly using `schedule.phaseGraph` (`initialPhaseId`, `phases[]`, `transitions[]`, `syncPoints[]`) instead of flattening conditional phases into fixed timestamps.
3. Mark potentially skipped tail mechanics with `"skippable": true`.
4. Never put job-specific actions, `burstWindows`, or mitigation commands into `.encounter.json` — those belong in `.job.json`.

## Inspect & Verify

After creating or editing the encounter file:

```powershell
dotnet $CliDll inspect --encounter-file <encounter-id>.encounter.json
dotnet $CliDll validate --level=L2 --encounter <encounter-id>.encounter.json
```

Ensure there are:
- Zero schema or interval ordering errors (`L1`).
- Zero unreachable phases, inescapable cycles, duplicate sibling triggers, or overlapping `syncPoints` (`L2`).
