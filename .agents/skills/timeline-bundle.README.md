# AEAssist4 Timeline Skills

Portable user-facing skill bundle for creating, customizing, iterating on, visualizing, and verifying AEAssist4 schema v4 encounter timelines (`.encounter.json`) and job timelines (`.job.json`).

## Included Skills

| Skill | Purpose |
|---|---|
| `aeassist4-encounter-timeline` | Create or update boss encounter timelines (`.encounter.json`) from FFLogs, Lumina data, or manual phase-graph authoring. |
| `aeassist4-job-timeline` | Export ACR capability manifests and generate job timelines (`.job.json`) with burst hold/resume and shortest-path mitigation plans. |
| `aeassist4-timeline-iterate` | Inspect, visualize (HTML Gantt), merge/patch across encounter updates, lock manual overrides, and write reactive rules/scripts. |
| `aeassist4-timeline-verify` | Run the 5-level verification gate (`L1`–`L3` + `L5` multi-path offline simulation) before deploying to AEAssist4. |

## Bundle Layout

When packaged (`TimelineSkills/`), the folder contains:

```text
TimelineSkills/
  README.md
  aeassist4-encounter-timeline/
  aeassist4-job-timeline/
  aeassist4-timeline-iterate/
  aeassist4-timeline-verify/
  scripts/
    render_timeline_html.py
  cli/
    AEAssist4.Timeline.Validator.dll   # Offline generator, inspector, capability exporter & L1-L5 validator
  job-profiles/                        # Default burst & mitigation profiles (bard, machinist, warrior, whitemage)
  capabilities/                        # Exported ACR capability manifests (acr-capabilities.<acrId>.json)
```

## Installation (Single Skill or Full Bundle)

Install either the full bundle or individual `aeassist4-*` skill directories into your agent's skills directory:

- **Claude Code**: copy `aeassist4-*` (and optionally `scripts/`, `cli/`, `job-profiles/`, `capabilities/`) to `~/.claude/skills/` or `<project>/.claude/skills/`.
- **Antigravity / Codex / Gemini CLI / Cursor**: copy `aeassist4-*` to `~/.agents/skills/` or `<workspace>/.agents/skills/` (or `~/.gemini/antigravity/skills/`).
- **OpenAgent / Generic Agent**: point the agent's skill loader at this directory or copy the folders into its configured skills path.

### CLI Discovery

All skills resolve the offline validator CLI using the following precedence (no hardcoded paths):

1. `$env:AEASSIST4_TIMELINE_CLI` (PowerShell) / `$AEASSIST4_TIMELINE_CLI` (POSIX) if set to the path of `AEAssist4.Timeline.Validator.dll`
2. `./cli/AEAssist4.Timeline.Validator.dll` (when running from the packaged `TimelineSkills/` root)
3. `./Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll` (when running from an AEAssist4 repository root)

To set the environment variable explicitly in PowerShell:

```powershell
$env:AEASSIST4_TIMELINE_CLI = (Resolve-Path ./cli/AEAssist4.Timeline.Validator.dll).Path
```

## Deploying Timelines to AEAssist4

Place validated files under your AEAssist4 plugin configuration directory (`Timelines/`):

- Encounter timeline: `<PluginConfig>/Timelines/encounters/<territoryId|default>/<encounterId>.encounter.json`
- Job timeline: `<PluginConfig>/Timelines/jobs/<territoryId|default>/<acrId>/<encounterId>.job.json`

## Interactive Gantt Visualization

Requires Python 3 (standard library only, no third-party packages):

```powershell
python ./scripts/render_timeline_html.py --encounter <fight.encounter.json> --job <fight.job.json> --out <timeline.html>
```
