---
name: aeassist4-timeline-iterate
description: Inspect, visualize with interactive Gantt HTML, customize, lock manual overrides, and incrementally patch AEAssist4 timelines across encounter updates.
---

# AEAssist4 Timeline Iterate

Use this skill when refining an existing timeline, resolving uncovered mechanics, locking manual decisions, or updating a `.job.json` after an `.encounter.json` revision.

## CLI & Script Resolution

Resolve the validator CLI in precedence order (`$env:AEASSIST4_TIMELINE_CLI` -> `aeassist4-skills.config.json` -> `%LocalAppData%\AEAssist4\timeline-cli.json` -> `./cli/AEAssist4.Timeline.Validator.dll` -> `./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll`):

```powershell
$SkillsCfg = Get-Content (Join-Path $PSScriptRoot "..\aeassist4-skills.config.json") -ErrorAction SilentlyContinue | ConvertFrom-Json
$UserCfgPath = Join-Path ([Environment]::GetFolderPath("LocalApplicationData")) "AEAssist4\timeline-cli.json"
$UserCfg = Get-Content $UserCfgPath -ErrorAction SilentlyContinue | ConvertFrom-Json
$Cli = @($env:AEASSIST4_TIMELINE_CLI, $SkillsCfg.cliDllPath, $UserCfg.cliDllPath, "./cli/AEAssist4.Timeline.Validator.dll", "./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll") |
       Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

$HtmlScript = @($SkillsCfg.scriptsDir, "./scripts", "./.agents/skills/scripts") |
              Where-Object { $_ } | ForEach-Object { Join-Path $_ "render_timeline_html.py" } |
              Where-Object { Test-Path $_ } | Select-Object -First 1
```

## Iteration Loop

### 1. Inspect, Render Visual Gantt, or Launch Local Timeline Studio

```powershell
dotnet $Cli inspect --encounter-file <fight.encounter.json> --job-file <fight.job.json> --profile <profile> --out inspect.md
python $HtmlScript --encounter <fight.encounter.json> --job <fight.job.json> --out timeline.html

# Or open the interactive Local Timeline Studio (drag timings, edit C# scripts, run L1-L5, save/deploy):
dotnet $Cli studio --encounter <fight.encounter.json> --job <fight.job.json>
```

Open `timeline.html` or use **Local Timeline Studio** (`http://127.0.0.1:<port>/`, or double-click `open-studio.bat`) in a browser to inspect phase transitions, downtime segments, burst holds, mitigation lead windows, uncovered mechanics, drag nodes (`100ms` snap with automatic `origin: "manual"`), run L1–L5 validation live, edit `scripts[]`, copy AI modification prompts, and save or deploy directly to AEAssist4.

### 2. Pin Manual Adjustments Safely

When adjusting a burst window or mitigation entry by hand:
- Set `"origin": "manual"` and `"locked": true` on the entry.
- Keep phase-relative `mitigationPlan` entries independent (each lowers to its own parallel branch, avoiding stuck waits on fast kills).
- Never chain unrelated phases inside a single sequential `sequence` node unless the earlier phase is guaranteed to finish before the later phase begins.

### 3. Merge When Encounter Changes

When the `.encounter.json` updates (new kill speed, adjusted offsets, new phases):

```powershell
dotnet $Cli generate-job `
  --encounter-file <updated.encounter.json> `
  --profile <profile> `
  --existing <old.job.json> `
  --out <updated.job.json>
```

`generate-job --existing` keeps all `"origin": "manual"` / `"locked": true` entries intact, regenerates `"auto"` entries with the updated `encounterHash`, and prints warnings if any locked `eventId` disappeared or shifted by `> 2000ms`.

### 4. Add Reactive Rules or Custom Scripts

Use `rules[]` or `scripts[]` (see [references/script-api-cheatsheet.md](references/script-api-cheatsheet.md)) for reactive triggers such as boss cast reactions, status/debuff cleansing, or job-gauge checks.

### 5. Re-Verify & Deploy

```powershell
dotnet $Cli validate --level=all --encounter <fight.encounter.json> --job <fight.job.json> --capabilities ./capabilities
dotnet $Cli deploy --encounter <fight.encounter.json> --job <fight.job.json>
```
