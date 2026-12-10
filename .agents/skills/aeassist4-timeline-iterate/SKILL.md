---
name: aeassist4-timeline-iterate
description: Inspect, visualize with interactive Gantt HTML, customize, lock manual overrides, and incrementally patch AEAssist4 timelines across encounter updates.
---

# AEAssist4 Timeline Iterate

Use this skill when refining an existing timeline, resolving uncovered mechanics, locking manual decisions, or updating a `.job.json` after an `.encounter.json` revision.

## CLI & Script Resolution

```powershell
$Cli = if ($env:AEASSIST4_TIMELINE_CLI) { $env:AEASSIST4_TIMELINE_CLI }
       elseif (Test-Path "./cli/AEAssist4.Timeline.Validator.dll") { "./cli/AEAssist4.Timeline.Validator.dll" }
       else { "./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll" }

$HtmlScript = if (Test-Path "./scripts/render_timeline_html.py") { "./scripts/render_timeline_html.py" }
              else { "./.agents/skills/scripts/render_timeline_html.py" }
```

## Iteration Loop

### 1. Inspect & Render Visual Gantt

```powershell
dotnet $Cli inspect --encounter-file <fight.encounter.json> --job-file <fight.job.json> --profile <profile> --out inspect.md
python $HtmlScript --encounter <fight.encounter.json> --job <fight.job.json> --out timeline.html
```

Open `timeline.html` in a browser to inspect phase transitions, downtime segments, burst holds, mitigation lead windows, and uncovered mechanics.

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

### 5. Re-Verify

```powershell
dotnet $Cli validate --level=all --encounter <fight.encounter.json> --job <fight.job.json> --capabilities ./capabilities
```
