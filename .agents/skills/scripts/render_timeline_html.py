#!/usr/bin/env python3
"""Render an AEAssist4 schema v4 encounter/job timeline (and JobPlanProjection) into a self-contained interactive HTML Gantt chart.

Uses Python 3 standard library only (zero external dependencies).
"""

from __future__ import annotations

import argparse
import html
import json
import os
import subprocess
import sys
from collections import deque
from pathlib import Path
from typing import Any


def parse_args(argv: list[str]) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Render AEAssist4 schema v4 .encounter.json + optional .job.json / --projection to interactive HTML Gantt."
    )
    parser.add_argument("input", nargs="?", help="Optional single encounter or projection JSON path.")
    parser.add_argument("--encounter", "-e", dest="encounter", help="Path to .encounter.json file.")
    parser.add_argument("--job", "-j", dest="job", help="Optional path to .job.json file.")
    parser.add_argument("--projection", "-p", dest="projection", help="Optional JobPlanProjection JSON path (from `parse-job`).")
    parser.add_argument("--cli", dest="cli", help="Optional path to AEAssist4.Timeline.Validator.dll for auto `parse-job`.")
    parser.add_argument("--out", "-o", dest="out", help="Output HTML path (defaults to <input>.html).")
    return parser.parse_args(argv)


def resolve_validator_cli(explicit_cli: str | None) -> Path | None:
    candidates: list[Path] = []
    if explicit_cli:
        candidates.append(Path(explicit_cli))
    env_cli = os.environ.get("AEASSIST4_TIMELINE_CLI")
    if env_cli:
        candidates.append(Path(env_cli))

    script_dir = Path(__file__).resolve().parent
    config_paths = [
        script_dir.parent / "aeassist4-skills.config.json",
        Path.cwd() / "aeassist4-skills.config.json",
        Path.home() / ".claude" / "skills" / "aeassist4-skills.config.json",
        Path.home() / ".agents" / "skills" / "aeassist4-skills.config.json",
        Path.home() / ".gemini" / "antigravity" / "skills" / "aeassist4-skills.config.json",
        Path.home() / ".cursor" / "skills" / "aeassist4-skills.config.json",
    ]
    local_app_data = os.environ.get("LOCALAPPDATA")
    if local_app_data:
        config_paths.append(Path(local_app_data) / "AEAssist4" / "timeline-cli.json")

    for cfg_path in config_paths:
        if cfg_path.is_file():
            try:
                cfg = json.loads(cfg_path.read_text(encoding="utf-8-sig"))
                cli_val = cfg.get("cliDllPath")
                if isinstance(cli_val, str) and cli_val.strip():
                    candidates.append(Path(cli_val.strip()))
            except Exception:
                pass

    candidates.extend([
        Path.cwd() / "cli" / "AEAssist4.Timeline.Validator.dll",
        script_dir.parent / "cli" / "AEAssist4.Timeline.Validator.dll",
        Path.cwd() / "Output" / "Tools" / "Timeline.Validator" / "AEAssist4.Timeline.Validator.dll",
    ])
    for parent in [Path.cwd(), *Path.cwd().parents, *script_dir.parents]:
        cand = parent / "Output" / "Tools" / "Timeline.Validator" / "AEAssist4.Timeline.Validator.dll"
        if cand not in candidates:
            candidates.append(cand)

    for cand in candidates:
        if cand.is_file():
            return cand
    return None


def invoke_parse_job(cli_dll: Path, enc_path: str, job_path: str) -> tuple[dict[str, Any] | None, list[dict[str, Any]], str | None]:
    cmd = ["dotnet", str(cli_dll), "parse-job", "--encounter", enc_path, "--job", job_path]
    proc = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    stdout = (proc.stdout or "").strip()
    stderr = (proc.stderr or "").strip()
    if not stdout:
        return None, [], stderr or f"parse-job exited with code {proc.returncode} and produced no output."

    try:
        payload = json.loads(stdout)
    except json.JSONDecodeError as ex:
        return None, [], f"failed to parse `parse-job` JSON output: {ex} ({stderr or stdout[:200]})"

    if isinstance(payload, dict) and "projection" in payload:
        return payload.get("projection"), list(payload.get("diagnostics") or []), None if payload.get("projection") else (stderr or "parse-job produced null projection.")
    return payload if isinstance(payload, dict) else None, [], None


def unwrap_projection_doc(raw: dict[str, Any]) -> tuple[dict[str, Any], list[dict[str, Any]]]:
    if "projection" in raw and isinstance(raw.get("projection"), dict):
        return raw["projection"], list(raw.get("diagnostics") or [])
    return raw, list(raw.get("diagnostics") or [])


def estimate_phase_duration(phase: dict[str, Any]) -> int:
    if phase.get("expectedDurationMs"):
        return max(1000, int(phase["expectedDurationMs"]))

    max_ev = 0
    for ev in phase.get("events") or []:
        offset = int(ev.get("offsetMs", 0))
        cast = max(1000, int(ev.get("castMs", 0)))
        max_ev = max(max_ev, offset + cast)

    max_win = 0
    for win in phase.get("windows") or []:
        max_win = max(max_win, int(win.get("offsetMs", 0)) + int(win.get("durationMs", 0)))

    max_time = 0
    for tr in phase.get("transitions") or []:
        trig = tr.get("trigger") or {}
        if str(trig.get("kind", "")).lower() == "time":
            max_time = max(max_time, int(trig.get("atMs", 0)))

    return max(1000, max(max_ev, max_win, max_time))


def compute_reference_phase_starts(phase_graph: dict[str, Any], length_ms: int) -> dict[str, int]:
    phases = phase_graph.get("phases") or []
    by_id = {p["id"]: p for p in phases if "id" in p}
    initial = phase_graph.get("initialPhaseId")
    if not initial or initial not in by_id:
        return {}

    starts: dict[str, int] = {initial: 0}
    queue: deque[str] = deque([initial])
    while queue:
        pid = queue.popleft()
        phase = by_id[pid]
        cur_start = starts[pid]
        dur = estimate_phase_duration(phase)
        for tr in phase.get("transitions") or []:
            target = tr.get("targetPhaseId")
            if target and target in by_id and target not in starts:
                starts[target] = min(length_ms, cur_start + dur)
                queue.append(target)

    for p in phases:
        pid = p.get("id")
        if pid and pid not in starts:
            starts[pid] = 0
    return starts


def format_span(span: dict[str, Any] | None) -> str:
    if not isinstance(span, dict) or not span.get("filePath"):
        return ""
    fp = str(span["filePath"])
    s = int(span.get("startLine", 1))
    e = int(span.get("endLine", s))
    return f"{fp}:L{s}-L{e}" if e > s else f"{fp}:L{s}"


def build_timeline_model(
    enc_doc: dict[str, Any] | None,
    job_doc: dict[str, Any] | None,
    projection: dict[str, Any] | None,
    diagnostics: list[dict[str, Any]] | None = None,
) -> dict[str, Any]:
    schedule = (enc_doc or {}).get("schedule") or {}
    length_ms = int(schedule.get("lengthMs", 180000))

    title = (
        (job_doc or {}).get("title")
        or (enc_doc or {}).get("title")
        or (job_doc or {}).get("id")
        or (enc_doc or {}).get("id")
        or (projection or {}).get("encounterId")
        or "AEAssist4 Timeline"
    )
    acr_id = (projection or {}).get("acrId") or (job_doc or {}).get("acrId") or "-"
    enc_id = (enc_doc or {}).get("id") or (projection or {}).get("encounterId") or (job_doc or {}).get("encounterId") or "-"

    phases_out: list[dict[str, Any]] = []
    windows_out: list[dict[str, Any]] = []
    events_out: list[dict[str, Any]] = []

    for seg in schedule.get("segments") or []:
        windows_out.append({
            "phaseId": "global",
            "startMs": int(seg.get("startMs", 0)),
            "endMs": int(seg.get("endMs", 0)),
            "window": str(seg.get("window", "untargetable")),
            "targetId": None,
        })

    for ev in schedule.get("events") or []:
        ev_id = str(ev.get("id", ""))
        offset = int(ev.get("offsetMs", 0))
        phase_id = str(ev.get("phaseId") or "global")
        events_out.append({
            "id": ev_id,
            "name": ev.get("name") or ev_id,
            "phaseId": phase_id,
            "localOffsetMs": offset,
            "absMs": offset,
            "castMs": int(ev.get("castMs", 0)),
            "kind": ev.get("kind", "Mechanic"),
            "damageType": ev.get("damageType", "Unknown"),
            "severity": ev.get("severity", "Medium"),
            "skippable": bool(ev.get("skippable", False)),
            "actionId": int(ev.get("actionId", 0)),
        })

    starts: dict[str, int] = {}
    phase_graph = schedule.get("phaseGraph")
    if isinstance(phase_graph, dict):
        starts = compute_reference_phase_starts(phase_graph, length_ms)
        phases = phase_graph.get("phases") or []
        for idx, phase in enumerate(phases):
            pid = str(phase.get("id", f"p{idx}"))
            pname = str(phase.get("name") or pid)
            start_ms = starts.get(pid, 0)
            dur = estimate_phase_duration(phase)
            end_ms = min(length_ms, start_ms + dur)
            phases_out.append({
                "id": pid,
                "name": pname,
                "startMs": start_ms,
                "endMs": max(start_ms + 1000, end_ms),
                "reentrant": bool(phase.get("reentrant", False)),
                "transitions": phase.get("transitions") or [],
                "syncPoints": phase.get("syncPoints") or [],
            })

            for win in phase.get("windows") or []:
                w_off = int(win.get("offsetMs", 0))
                w_dur = int(win.get("durationMs", 0))
                windows_out.append({
                    "phaseId": pid,
                    "startMs": start_ms + w_off,
                    "endMs": min(length_ms, start_ms + w_off + w_dur),
                    "window": str(win.get("window", "untargetable")),
                    "targetId": win.get("targetId"),
                })

            for ev in phase.get("events") or []:
                ev_id = str(ev.get("id", ""))
                offset = int(ev.get("offsetMs", 0))
                abs_ms = start_ms + offset
                events_out.append({
                    "id": ev_id,
                    "name": ev.get("name") or ev_id,
                    "phaseId": pid,
                    "localOffsetMs": offset,
                    "absMs": abs_ms,
                    "castMs": int(ev.get("castMs", 0)),
                    "kind": ev.get("kind", "Mechanic"),
                    "damageType": ev.get("damageType", "Unknown"),
                    "severity": ev.get("severity", "Medium"),
                    "skippable": bool(ev.get("skippable", False)),
                    "actionId": int(ev.get("actionId", 0)),
                })

    if not phases_out:
        phases_out.append({
            "id": "global",
            "name": "Global Timeline",
            "startMs": 0,
            "endMs": length_ms,
            "reentrant": False,
            "transitions": [],
            "syncPoints": [],
        })

    bursts_out: list[dict[str, Any]] = []
    mechanics_out: list[dict[str, Any]] = []
    reactives_out: list[dict[str, Any]] = []
    uncovered_out: list[dict[str, Any]] = []
    scripts_out: list[dict[str, Any]] = []

    if projection:
        scripts_out = list(projection.get("scripts") or [])
        for b in projection.get("burstWindows") or []:
            pid = str(b.get("phaseId") or "global")
            base_ms = starts.get(pid, 0)
            s_ms = int(b.get("nominalStartMs") if b.get("nominalStartMs") is not None else base_ms + int(b.get("startMs", 0)))
            e_ms = int(b.get("nominalEndMs") if b.get("nominalEndMs") is not None else base_ms + int(b.get("endMs", 0)))
            bursts_out.append({
                "phaseId": pid,
                "startMs": s_ms,
                "endMs": max(s_ms + 500, e_ms),
                "localStartMs": int(b.get("startMs", 0)),
                "localEndMs": int(b.get("endMs", 0)),
                "mode": str(b.get("mode", "allowed")).lower(),
                "sourceLoc": format_span(b.get("sourceSpan")),
                "sourceSpan": b.get("sourceSpan"),
            })

        for w in projection.get("mechanicWatches") or []:
            pid = str(w.get("phaseId") or "global")
            base_ms = starts.get(pid, 0)
            plot_ms = int(
                w["nominalPlotMs"]
                if w.get("nominalPlotMs") is not None
                else (base_ms + int(w.get("triggerOffsetMs") or w.get("eventOffsetMs") or 0))
            )
            win_ms = max(800, int(w.get("windowMs") or 2000))
            mechanics_out.append({
                "index": int(w.get("index", 0)),
                "phaseId": pid,
                "eventId": w.get("eventId") or "",
                "eventName": w.get("eventName") or "",
                "actionId": int(w.get("actionId", 0)),
                "kind": w.get("kind") or "",
                "severity": w.get("severity") or "",
                "anchor": w.get("anchor") or "impact",
                "leadMs": int(w.get("leadMs") or 0),
                "plotMs": max(0, plot_ms),
                "windowMs": win_ms,
                "displayName": w.get("displayName") or w.get("directCommand") or w.get("handlerMethodName") or "watch",
                "actionKind": w.get("actionKind") or "",
                "isConditional": bool(w.get("isConditional", False)),
                "directCommand": w.get("directCommand") or "",
                "handlerMethodName": w.get("handlerMethodName") or "",
                "extractedCommands": w.get("extractedCommands") or [],
                "extractedMutations": w.get("extractedMutations") or [],
                "extractedHotkeys": w.get("extractedHotkeys") or [],
                "cooldownMs": int(w.get("cooldownMs") or 0),
                "note": w.get("note") or "",
                "sourceLoc": format_span(w.get("sourceSpan")),
                "handlerLoc": format_span(w.get("handlerMethodSpan")),
                "sourceSpan": w.get("sourceSpan"),
                "handlerMethodSpan": w.get("handlerMethodSpan"),
            })

        for w in projection.get("reactiveWatches") or []:
            pid = str(w.get("phaseId") or "global")
            base_ms = starts.get(pid, 0)
            plot_ms = max(0, base_ms + int(w.get("offsetMs") or 0))
            reactives_out.append({
                "index": int(w.get("index", 0)),
                "kind": w.get("kind") or "Reactive",
                "phaseId": pid,
                "offsetMs": int(w.get("offsetMs") or 0),
                "plotMs": plot_ms,
                "windowMs": max(800, int(w.get("windowMs") or 2000)),
                "triggerSummary": w.get("triggerSummary") or "",
                "actionKind": w.get("actionKind") or "",
                "isConditional": bool(w.get("isConditional", False)),
                "directCommand": w.get("directCommand") or "",
                "handlerMethodName": w.get("handlerMethodName") or "",
                "extractedCommands": w.get("extractedCommands") or [],
                "extractedMutations": w.get("extractedMutations") or [],
                "extractedHotkeys": w.get("extractedHotkeys") or [],
                "cooldownMs": int(w.get("cooldownMs") or 0),
                "note": w.get("note") or "",
                "sourceLoc": format_span(w.get("sourceSpan")),
                "handlerLoc": format_span(w.get("handlerMethodSpan")),
                "sourceSpan": w.get("sourceSpan"),
                "handlerMethodSpan": w.get("handlerMethodSpan"),
            })

        for u in projection.get("uncoveredEvents") or []:
            pid = str(u.get("phaseId") or "global")
            base_ms = starts.get(pid, 0)
            uncovered_out.append({
                "eventId": u.get("eventId") or "",
                "phaseId": pid,
                "name": u.get("name") or u.get("eventId") or "",
                "offsetMs": int(u.get("offsetMs") or 0),
                "impactAtMs": int(u.get("impactAtMs") or 0),
                "absMs": base_ms + int(u.get("offsetMs") or 0),
                "kind": u.get("kind") or "",
                "severity": u.get("severity") or "",
                "damageType": u.get("damageType") or "",
            })

    return {
        "title": title,
        "encounterId": enc_id,
        "acrId": acr_id,
        "lengthMs": length_ms,
        "phases": phases_out,
        "windows": windows_out,
        "events": sorted(events_out, key=lambda x: (x["absMs"], x["id"])),
        "scripts": scripts_out,
        "bursts": bursts_out,
        "mechanicWatches": mechanics_out,
        "reactiveWatches": reactives_out,
        "uncoveredEvents": uncovered_out,
        "diagnostics": diagnostics or [],
        "unresolved": (job_doc or {}).get("unresolved") or (enc_doc or {}).get("unresolved") or [],
    }


HTML_TEMPLATE = """<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1.0" />
<title>__TITLE__</title>
<style>
  :root {
    --bg: #0f172a;
    --panel: #1e293b;
    --panel2: #162033;
    --border: #334155;
    --text: #e2e8f0;
    --muted: #94a3b8;
    --accent: #38bdf8;
    --green: #22c55e;
    --amber: #f59e0b;
    --red: #ef4444;
    --purple: #a855f7;
    --gold: #facc15;
  }
  * { box-sizing: border-box; }
  body { margin: 0; font-family: system-ui, -apple-system, Segoe UI, Roboto, sans-serif; background: var(--bg); color: var(--text); }
  header { padding: 14px 20px; border-bottom: 1px solid var(--border); background: var(--panel); display: flex; flex-wrap: wrap; gap: 16px; align-items: center; justify-content: space-between; }
  h1 { margin: 0; font-size: 18px; font-weight: 600; }
  .meta { display: flex; gap: 10px; flex-wrap: wrap; font-size: 12px; color: var(--muted); }
  .pill { background: var(--panel2); border: 1px solid var(--border); padding: 3px 9px; border-radius: 999px; }
  .controls { padding: 10px 20px; border-bottom: 1px solid var(--border); display: flex; flex-wrap: wrap; gap: 12px; align-items: center; background: var(--panel2); font-size: 13px; }
  .controls input, .controls select { background: var(--bg); color: var(--text); border: 1px solid var(--border); border-radius: 6px; padding: 4px 8px; }
  .gantt-wrap { overflow-x: auto; border-bottom: 1px solid var(--border); background: #0b1120; position: relative; }
  .gantt-inner { min-width: 100%; position: relative; }
  .track { display: flex; border-bottom: 1px solid #1e293b; min-height: 44px; align-items: stretch; }
  .track-label { width: 154px; min-width: 154px; padding: 8px 12px; background: var(--panel); border-right: 1px solid var(--border); font-size: 12px; font-weight: 600; color: var(--muted); position: sticky; left: 0; z-index: 5; display: flex; align-items: center; }
  .track-lane { position: relative; flex: 1; min-height: 44px; }
  .ruler { height: 26px; min-height: 26px; background: #0f172a; border-bottom: 1px solid var(--border); }
  .tick { position: absolute; top: 0; bottom: 0; border-left: 1px solid #1e293b; font-size: 10px; color: var(--muted); padding: 4px 0 0 4px; pointer-events: none; }
  .bar { position: absolute; height: 24px; border-radius: 5px; padding: 0 6px; font-size: 11px; line-height: 22px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; cursor: pointer; border: 1px solid rgba(255,255,255,0.18); display: flex; align-items: center; gap: 4px; }
  .bar:hover { filter: brightness(1.18); z-index: 4; }
  .bar-phase { background: rgba(56,189,248,0.22); border-color: #38bdf8; color: #bae6fd; }
  .bar-window { background: rgba(245,158,11,0.28); border-color: #f59e0b; color: #fde68a; }
  .bar-burst-allowed { background: rgba(34,197,94,0.28); border-color: #22c55e; color: #bbf7d0; }
  .bar-burst-forbidden { background: rgba(239,68,68,0.28); border-color: #ef4444; color: #fecaca; }
  .bar-mit { background: rgba(168,85,247,0.32); border-color: #a855f7; color: #e9d5ff; }
  .bar-reactive { background: rgba(14,165,233,0.28); border-color: #38bdf8; color: #e0f2fe; }
  .bar-conditional { border-color: var(--gold); box-shadow: 0 0 0 1px rgba(250,204,21,0.28); }
  .bar-uncovered { box-shadow: 0 0 0 1px rgba(245,158,11,0.75); }
  .badge-cond { font-size: 10px; font-weight: 700; padding: 0 4px; border-radius: 3px; background: rgba(250,204,21,0.22); border: 1px solid rgba(250,204,21,0.55); color: #fde047; line-height: 15px; flex-shrink: 0; }
  .cd-span { position: absolute; height: 5px; background: rgba(168,85,247,0.22); border: 1px dashed rgba(168,85,247,0.6); border-radius: 3px; pointer-events: none; z-index: 2; }
  .bar-ev-Low { background: rgba(100,116,139,0.35); border-color: #64748b; }
  .bar-ev-Medium { background: rgba(56,189,248,0.32); border-color: #38bdf8; }
  .bar-ev-High { background: rgba(245,158,11,0.38); border-color: #f59e0b; }
  .bar-ev-Lethal { background: rgba(239,68,68,0.45); border-color: #ef4444; }
  .lower { display: grid; grid-template-columns: 1fr 380px; gap: 16px; padding: 16px 20px; }
  @media (max-width: 1000px) { .lower { grid-template-columns: 1fr; } }
  .card { background: var(--panel); border: 1px solid var(--border); border-radius: 8px; padding: 12px 14px; margin-bottom: 14px; }
  .card h2 { margin: 0 0 10px 0; font-size: 14px; color: var(--accent); }
  table { width: 100%; border-collapse: collapse; font-size: 12px; }
  th, td { padding: 6px 8px; border-bottom: 1px solid var(--border); text-align: left; }
  th { color: var(--muted); font-weight: 600; }
  tr:hover td { background: rgba(56,189,248,0.08); cursor: pointer; }
  tr.uncov-row td { background: rgba(245,158,11,0.08); }
  pre { margin: 0; white-space: pre-wrap; word-break: break-word; font-size: 12px; color: #cbd5e1; }
  code { font-family: Consolas, "Cascadia Code", monospace; font-size: 11px; color: #7dd3fc; }
</style>
</head>
<body>
<header>
  <div>
    <h1 id="title"></h1>
    <div class="meta" id="meta"></div>
  </div>
  <div class="meta" id="legend">
    <span class="pill">Phase</span>
    <span class="pill" style="border-color:#f59e0b;">Downtime / High / Uncovered</span>
    <span class="pill" style="border-color:#ef4444;">Forbidden / Lethal</span>
    <span class="pill" style="border-color:#22c55e;">Burst Allowed</span>
    <span class="pill" style="border-color:#a855f7;">Mechanic Watch</span>
    <span class="pill" style="border-color:#38bdf8;">Reactive Watch</span>
    <span class="pill" style="border-color:#facc15;">⚡ Conditional C#</span>
  </div>
</header>
<div class="controls">
  <label>Zoom <input id="zoom" type="range" min="2" max="24" value="8" /> <span id="zoomVal">8 px/s</span></label>
  <label>Phase <select id="phaseFilter"><option value="">All phases</option></select></label>
  <label>Severity <select id="sevFilter"><option value="">All severities</option><option>Low</option><option>Medium</option><option>High</option><option>Lethal</option></select></label>
  <label>Search <input id="search" type="text" placeholder="mechanic / command / file..." /></label>
</div>
<div class="gantt-wrap">
  <div class="gantt-inner" id="gantt"></div>
</div>
<div class="lower">
  <div>
    <div class="card">
      <h2>Mechanics &amp; Watches</h2>
      <div style="max-height:360px;overflow:auto;">
        <table>
          <thead><tr><th>Abs</th><th>Phase</th><th>Local</th><th>Mechanic</th><th>Kind / Damage / Severity</th><th>Watch / Source</th></tr></thead>
          <tbody id="tbody"></tbody>
        </table>
      </div>
    </div>
    <div class="card" id="uncoveredCard" style="display:none;">
      <h2 style="color:#fde68a;">Uncovered Critical Mechanics</h2>
      <div style="max-height:240px;overflow:auto;">
        <table>
          <thead><tr><th>Abs</th><th>Phase</th><th>Mechanic</th><th>Kind / Damage / Severity</th></tr></thead>
          <tbody id="uncovBody"></tbody>
        </table>
      </div>
    </div>
  </div>
  <div class="card">
    <h2>Inspector</h2>
    <pre id="inspector">Click any bar or table row to inspect details.</pre>
  </div>
</div>
<script>
const MODEL = __MODEL_JSON__;

function fmt(ms) {
  const s = ms / 1000;
  const m = Math.floor(s / 60);
  const r = (s - m * 60).toFixed(1).padStart(4, '0');
  return `${String(m).padStart(2,'0')}:${r}`;
}

function esc(s) {
  return String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
}

document.getElementById('title').textContent = MODEL.title;
document.getElementById('meta').innerHTML = [
  `<span class="pill">Encounter: ${esc(MODEL.encounterId)}</span>`,
  `<span class="pill">ACR: ${esc(MODEL.acrId)}</span>`,
  `<span class="pill">Length: ${fmt(MODEL.lengthMs)} (${Number(MODEL.lengthMs)}ms)</span>`,
  `<span class="pill">Phases: ${MODEL.phases.length}</span>`,
  `<span class="pill">Events: ${MODEL.events.length}</span>`,
  `<span class="pill">Bursts: ${MODEL.bursts.length}</span>`,
  `<span class="pill">Mechanic Watches: ${MODEL.mechanicWatches.length}</span>`,
  `<span class="pill">Reactive Watches: ${MODEL.reactiveWatches.length}</span>`,
  `<span class="pill" style="${MODEL.uncoveredEvents.length > 0 ? 'border-color:#f59e0b;color:#fde68a;' : ''}">Uncovered Critical: ${MODEL.uncoveredEvents.length}</span>`
].join('');

const phaseSel = document.getElementById('phaseFilter');
for (const p of MODEL.phases) {
  const opt = document.createElement('option');
  opt.value = p.id;
  opt.textContent = `${p.id} (${p.name})`;
  phaseSel.appendChild(opt);
}

const watchByEv = new Map();
for (const m of MODEL.mechanicWatches) {
  if (!watchByEv.has(m.eventId)) watchByEv.set(m.eventId, []);
  watchByEv.get(m.eventId).push(m);
}
const uncoveredIdSet = new Set(MODEL.uncoveredEvents.map(u => u.eventId));

function inspectObj(obj) {
  document.getElementById('inspector').textContent = JSON.stringify(obj, null, 2);
}

function packRows(items, xStartFn, widthFn) {
  const sorted = items.slice().sort((a, b) => xStartFn(a) - xStartFn(b));
  const rowEnds = [];
  for (const item of sorted) {
    const xs = xStartFn(item), w = widthFn(item);
    let r = -1;
    for (let i = 0; i < rowEnds.length; i++) { if (rowEnds[i] + 6 <= xs) { r = i; break; } }
    if (r < 0) { r = rowEnds.length; rowEnds.push(0); }
    item.__row = r;
    rowEnds[r] = xs + w;
  }
  return { items: sorted, rowCount: Math.max(1, rowEnds.length) };
}

function render() {
  const pxPerSec = Number(document.getElementById('zoom').value);
  document.getElementById('zoomVal').textContent = `${pxPerSec} px/s`;
  const phaseFilter = phaseSel.value;
  const sevFilter = document.getElementById('sevFilter').value;
  const q = document.getElementById('search').value.trim().toLowerCase();

  const laneWidth = Math.max(800, Math.ceil((MODEL.lengthMs / 1000) * pxPerSec) + 80);
  const gantt = document.getElementById('gantt');
  gantt.style.width = `${laneWidth + 154}px`;
  gantt.innerHTML = '';

  const xOf = ms => Math.max(0, Math.round((ms / 1000) * pxPerSec));
  const wOf = (s, e) => Math.max(16, xOf(e) - xOf(s));

  const rulerTrack = document.createElement('div');
  rulerTrack.className = 'track ruler';
  rulerTrack.innerHTML = '<div class="track-label">Time</div><div class="track-lane"></div>';
  const rLane = rulerTrack.querySelector('.track-lane');
  const stepMs = pxPerSec >= 12 ? 10000 : 30000;
  for (let t = 0; t <= MODEL.lengthMs; t += stepMs) {
    const tick = document.createElement('div');
    tick.className = 'tick';
    tick.style.left = `${xOf(t)}px`;
    tick.textContent = fmt(t);
    rLane.appendChild(tick);
  }
  gantt.appendChild(rulerTrack);

  function addTrack(label, items, xStartFn, widthFn, pitch, renderIntoLane) {
    const row = document.createElement('div');
    row.className = 'track';
    row.innerHTML = `<div class="track-label">${esc(label)}</div><div class="track-lane"></div>`;
    const lane = row.querySelector('.track-lane');
    const packed = packRows(items, xStartFn, widthFn);
    lane.style.height = `${packed.rowCount * pitch + 10}px`;
    for (const item of packed.items) {
      renderIntoLane(item, lane, 6 + item.__row * pitch);
    }
    gantt.appendChild(row);
  }

  addTrack('Phases', MODEL.phases.filter(p => !phaseFilter || p.id === phaseFilter),
    p => xOf(p.startMs), p => wOf(p.startMs, p.endMs), 30,
    (p, lane, top) => {
      const div = document.createElement('div');
      div.className = 'bar bar-phase';
      div.style.top = `${top}px`; div.style.left = `${xOf(p.startMs)}px`; div.style.width = `${wOf(p.startMs, p.endMs)}px`;
      div.textContent = `${p.id}: ${p.name}`;
      div.addEventListener('click', () => inspectObj(p));
      lane.appendChild(div);
    });

  addTrack('Downtime', MODEL.windows.filter(win => !phaseFilter || win.phaseId === phaseFilter),
    win => xOf(win.startMs), win => wOf(win.startMs, win.endMs), 30,
    (win, lane, top) => {
      const div = document.createElement('div');
      div.className = 'bar bar-window';
      div.style.top = `${top}px`; div.style.left = `${xOf(win.startMs)}px`; div.style.width = `${wOf(win.startMs, win.endMs)}px`;
      div.textContent = win.targetId ? `${win.window} (${win.targetId})` : win.window;
      div.addEventListener('click', () => inspectObj(win));
      lane.appendChild(div);
    });

  const filteredEvents = MODEL.events.filter(ev => {
    if (phaseFilter && ev.phaseId !== phaseFilter) return false;
    if (sevFilter && ev.severity !== sevFilter) return false;
    if (q && !(`${ev.name} ${ev.id} ${ev.kind}`.toLowerCase().includes(q))) return false;
    return true;
  });

  addTrack('Mechanics', filteredEvents,
    ev => xOf(ev.absMs), ev => Math.max(96, wOf(ev.absMs, ev.absMs + Math.max(1500, ev.castMs))), 30,
    (ev, lane, top) => {
      const isUncov = uncoveredIdSet.has(ev.id);
      const div = document.createElement('div');
      div.className = `bar bar-ev-${ev.severity}${isUncov ? ' bar-uncovered' : ''}`;
      div.style.top = `${top}px`; div.style.left = `${xOf(ev.absMs)}px`;
      div.style.width = `${Math.max(96, wOf(ev.absMs, ev.absMs + Math.max(1500, ev.castMs)))}px`;
      div.textContent = `${ev.name} (${ev.severity})${isUncov ? ' [!]' : ''}`;
      div.addEventListener('click', () => inspectObj({ event: ev, watches: watchByEv.get(ev.id) || [] }));
      lane.appendChild(div);
    });

  addTrack('Burst Plan', MODEL.bursts.filter(b => !phaseFilter || !b.phaseId || b.phaseId === phaseFilter),
    b => xOf(b.startMs), b => wOf(b.startMs, b.endMs), 30,
    (b, lane, top) => {
      const div = document.createElement('div');
      div.className = b.mode === 'forbidden' ? 'bar bar-burst-forbidden' : 'bar bar-burst-allowed';
      div.style.top = `${top}px`; div.style.left = `${xOf(b.startMs)}px`; div.style.width = `${wOf(b.startMs, b.endMs)}px`;
      div.title = `${b.mode} (${b.sourceLoc || ''})`;
      div.textContent = `${b.mode === 'forbidden' ? 'HOLD' : 'BURST'}${b.sourceLoc ? ' · ' + b.sourceLoc.split('/').pop() : ''}`;
      div.addEventListener('click', () => inspectObj(b));
      lane.appendChild(div);
    });

  const filteredMechs = MODEL.mechanicWatches.filter(m => {
    if (phaseFilter && m.phaseId !== phaseFilter) return false;
    if (q && !(`${m.displayName} ${m.directCommand} ${m.handlerMethodName} ${m.eventId} ${m.eventName} ${m.sourceLoc}`.toLowerCase().includes(q))) return false;
    return true;
  });

  addTrack('Mechanic Watches', filteredMechs,
    m => xOf(m.plotMs), m => Math.max(120, (m.displayName.length * 7) + (m.isConditional ? 90 : 28)), 36,
    (m, lane, top) => {
      if (m.cooldownMs > 0) {
        const cd = document.createElement('div');
        cd.className = 'cd-span';
        cd.style.top = `${top + 25}px`;
        cd.style.left = `${xOf(m.plotMs)}px`;
        cd.style.width = `${Math.min(Math.max(12, xOf(m.plotMs + m.cooldownMs) - xOf(m.plotMs)), Math.max(12, laneWidth - xOf(m.plotMs) - 6))}px`;
        cd.title = `CD: ${m.cooldownMs}ms`;
        lane.appendChild(cd);
      }
      const div = document.createElement('div');
      div.className = `bar bar-mit${m.isConditional ? ' bar-conditional' : ''}`;
      div.style.top = `${top}px`; div.style.left = `${xOf(m.plotMs)}px`;
      div.style.width = `${Math.max(120, Math.min(260, m.displayName.length * 7 + (m.isConditional ? 95 : 28)))}px`;
      div.title = `${m.displayName} @ ${fmt(m.plotMs)} | ${m.sourceLoc}`;
      const condHtml = m.isConditional ? `<span class="badge-cond">⚡ ${esc(m.handlerMethodName || 'C#')}</span>` : '';
      div.innerHTML = `<span>${esc(m.displayName)}</span>${condHtml}`;
      div.addEventListener('click', () => inspectObj(m));
      lane.appendChild(div);
    });

  const filteredReactives = MODEL.reactiveWatches.filter(r => {
    if (phaseFilter && r.phaseId !== phaseFilter) return false;
    if (q && !(`${r.kind} ${r.triggerSummary} ${r.directCommand} ${r.handlerMethodName} ${r.sourceLoc}`.toLowerCase().includes(q))) return false;
    return true;
  });

  if (filteredReactives.length > 0 || MODEL.reactiveWatches.length > 0) {
    addTrack('Reactive Watches', filteredReactives,
      r => xOf(r.plotMs), r => Math.max(130, (`${r.kind}: ${r.triggerSummary}`.length * 7) + (r.isConditional ? 90 : 28)), 36,
      (r, lane, top) => {
        if (r.cooldownMs > 0) {
          const cd = document.createElement('div');
          cd.className = 'cd-span';
          cd.style.top = `${top + 25}px`;
          cd.style.left = `${xOf(r.plotMs)}px`;
          cd.style.width = `${Math.min(Math.max(12, xOf(r.plotMs + r.cooldownMs) - xOf(r.plotMs)), Math.max(12, laneWidth - xOf(r.plotMs) - 6))}px`;
          cd.title = `CD: ${r.cooldownMs}ms`;
          lane.appendChild(cd);
        }
        const div = document.createElement('div');
        div.className = `bar bar-reactive${r.isConditional ? ' bar-conditional' : ''}`;
        div.style.top = `${top}px`; div.style.left = `${xOf(r.plotMs)}px`;
        const lbl = `${r.kind}: ${r.directCommand || r.triggerSummary}`;
        div.style.width = `${Math.max(130, Math.min(260, lbl.length * 7 + (r.isConditional ? 95 : 28)))}px`;
        div.title = `${r.kind} (${r.triggerSummary}) @ ${fmt(r.plotMs)} | ${r.sourceLoc}`;
        const condHtml = r.isConditional ? `<span class="badge-cond">⚡ ${esc(r.handlerMethodName || 'C#')}</span>` : '';
        div.innerHTML = `<span>${esc(lbl)}</span>${condHtml}`;
        div.addEventListener('click', () => inspectObj(r));
        lane.appendChild(div);
      });
  }

  const tbody = document.getElementById('tbody');
  tbody.innerHTML = '';
  for (const ev of filteredEvents) {
    const ws = watchByEv.get(ev.id) || [];
    const watchStr = ws.map(m => `${m.isConditional ? '⚡ ' + (m.handlerMethodName || 'C#') : m.displayName}${m.sourceLoc ? ' [' + m.sourceLoc + ']' : ''}`).join(', ') || (uncoveredIdSet.has(ev.id) ? 'UNCOVERED' : '-');
    const tr = document.createElement('tr');
    if (uncoveredIdSet.has(ev.id)) tr.className = 'uncov-row';
    tr.innerHTML = `<td>${fmt(ev.absMs)}</td><td>${esc(ev.phaseId)}</td><td>${fmt(ev.localOffsetMs)}</td><td>${esc(ev.name)}</td><td>${esc(ev.kind)} / ${esc(ev.damageType)} / ${esc(ev.severity)}</td><td><code>${esc(watchStr)}</code></td>`;
    tr.addEventListener('click', () => inspectObj({ event: ev, watches: ws }));
    tbody.appendChild(tr);
  }

  const uncovFiltered = MODEL.uncoveredEvents.filter(u => {
    if (phaseFilter && u.phaseId !== phaseFilter) return false;
    if (sevFilter && u.severity !== sevFilter) return false;
    if (q && !(`${u.name} ${u.eventId} ${u.kind}`.toLowerCase().includes(q))) return false;
    return true;
  });
  const uncovCard = document.getElementById('uncoveredCard');
  const uncovBody = document.getElementById('uncovBody');
  if (MODEL.uncoveredEvents.length > 0) {
    uncovCard.style.display = 'block';
    uncovBody.innerHTML = '';
    for (const u of uncovFiltered) {
      const tr = document.createElement('tr');
      tr.className = 'uncov-row';
      tr.innerHTML = `<td>${fmt(u.absMs)}</td><td>${esc(u.phaseId)}</td><td>${esc(u.name)}</td><td>${esc(u.kind)} / ${esc(u.damageType)} / ${esc(u.severity)}</td>`;
      tr.addEventListener('click', () => inspectObj(u));
      uncovBody.appendChild(tr);
    }
  }
}

['zoom', 'phaseFilter', 'sevFilter', 'search'].forEach(id => {
  document.getElementById(id).addEventListener('input', render);
});
render();
</script>
</body>
</html>
"""


def render_html(model: dict[str, Any]) -> str:
    safe_title = html.escape(str(model.get("title", "AEAssist4 Timeline")))
    model_json = json.dumps(model, ensure_ascii=False).replace("</", "<\\/")
    return HTML_TEMPLATE.replace("__TITLE__", safe_title).replace("__MODEL_JSON__", model_json)


def main(argv: list[str]) -> int:
    args = parse_args(argv)
    enc_path = args.encounter or args.input
    job_path = args.job
    proj_path = args.projection

    if not enc_path and not job_path and not proj_path:
        print("error: provide --encounter <path>, --job <path>, and/or --projection <plan.json>.", file=sys.stderr)
        return 2

    enc_doc: dict[str, Any] | None = None
    job_doc: dict[str, Any] | None = None
    projection: dict[str, Any] | None = None
    diagnostics: list[dict[str, Any]] = []

    if enc_path:
        p = Path(enc_path)
        if not p.is_file():
            print(f"error: file not found: {enc_path}", file=sys.stderr)
            return 2
        loaded = json.loads(p.read_text(encoding="utf-8-sig"))
        if not args.encounter and isinstance(loaded, dict) and ("mechanicWatches" in loaded or "projection" in loaded):
            projection, diagnostics = unwrap_projection_doc(loaded)
        elif not args.encounter and isinstance(loaded, dict) and loaded.get("kind") == "job" and not loaded.get("schedule"):
            job_doc = loaded
            job_path = enc_path
            enc_path = None
        else:
            enc_doc = loaded

    if job_path:
        jp = Path(job_path)
        if not jp.is_file():
            print(f"error: job file not found: {job_path}", file=sys.stderr)
            return 2
        job_doc = json.loads(jp.read_text(encoding="utf-8-sig"))

    if proj_path:
        pp = Path(proj_path)
        if not pp.is_file():
            print(f"error: projection file not found: {proj_path}", file=sys.stderr)
            return 2
        raw_proj = json.loads(pp.read_text(encoding="utf-8-sig"))
        projection, diagnostics = unwrap_projection_doc(raw_proj)
    elif job_path:
        if not enc_path:
            print(
                "error: --job requires --encounter <enc.json> (to auto-run `parse-job`) or explicit --projection <plan.json>.",
                file=sys.stderr,
            )
            return 2
        cli_dll = resolve_validator_cli(args.cli)
        if cli_dll is None:
            print(
                "error: AEAssist4.Timeline.Validator.dll not found to run `parse-job` for --job. "
                "Build AEAssist4.Timeline.Validator, set AEASSIST4_TIMELINE_CLI / --cli, or pass --projection <plan.json>.",
                file=sys.stderr,
            )
            return 2
        projection, diagnostics, err = invoke_parse_job(cli_dll, enc_path, job_path)
        for d in diagnostics:
            loc = f" ({d['location']})" if d.get("location") else ""
            print(f"[{d.get('level', 'L?')}/{d.get('severity', 'info')}] {d.get('code', '')}: {d.get('message', '')}{loc}", file=sys.stderr)
        if projection is None:
            print(f"error: failed to obtain JobPlanProjection via `parse-job`: {err}", file=sys.stderr)
            return 1

    model = build_timeline_model(enc_doc, job_doc, projection, diagnostics)
    html_text = render_html(model)

    if args.out:
        out_path = Path(args.out)
    else:
        base = Path(job_path or proj_path or enc_path or "timeline.json")
        out_path = base.with_suffix(".html")

    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(html_text, encoding="utf-8")
    print(
        f"OK   rendered {out_path} (events={len(model['events'])}, bursts={len(model['bursts'])}, "
        f"mechanicWatches={len(model['mechanicWatches'])}, reactiveWatches={len(model['reactiveWatches'])}, "
        f"uncovered={len(model['uncoveredEvents'])})"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
