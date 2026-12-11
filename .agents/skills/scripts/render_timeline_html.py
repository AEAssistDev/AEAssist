#!/usr/bin/env python3
"""Render an AEAssist4 schema v4 encounter/job timeline into a self-contained interactive HTML Gantt chart.

Uses Python 3 standard library only (zero external dependencies).
"""

from __future__ import annotations

import argparse
import html
import json
import sys
from collections import deque
from pathlib import Path
from typing import Any


def parse_args(argv: list[str]) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Render AEAssist4 schema v4 .encounter.json + optional .job.json to interactive HTML Gantt."
    )
    parser.add_argument("input", nargs="?", help="Optional single unified or encounter JSON path.")
    parser.add_argument("--encounter", "-e", dest="encounter", help="Path to .encounter.json file.")
    parser.add_argument("--job", "-j", dest="job", help="Optional path to .job.json file.")
    parser.add_argument("--out", "-o", dest="out", help="Output HTML path (defaults to <input>.html).")
    return parser.parse_args(argv)


def estimate_phase_duration(phase: dict[str, Any]) -> int:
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


def build_timeline_model(enc_doc: dict[str, Any] | None, job_doc: dict[str, Any] | None) -> dict[str, Any]:
    schedule = (enc_doc or {}).get("schedule") or (job_doc or {}).get("schedule") or {}
    length_ms = int(schedule.get("lengthMs", 180000))

    title = (
        (job_doc or {}).get("title")
        or (enc_doc or {}).get("title")
        or (job_doc or {}).get("id")
        or (enc_doc or {}).get("id")
        or "AEAssist4 Timeline"
    )
    acr_id = (job_doc or {}).get("acrId") or "-"
    enc_id = (enc_doc or {}).get("id") or (job_doc or {}).get("encounterId") or "-"

    phases_out: list[dict[str, Any]] = []
    windows_out: list[dict[str, Any]] = []
    events_out: list[dict[str, Any]] = []
    event_ref_map: dict[str, tuple[str, int, int]] = {}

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
        event_ref_map[ev_id] = (phase_id, 0, offset)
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
                event_ref_map[ev_id] = (pid, start_ms, offset)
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
    burst_plan = (job_doc or {}).get("burstPlan")
    raw_bursts: list[Any] = []
    if isinstance(burst_plan, dict):
        raw_bursts = burst_plan.get("windows") or []
    elif isinstance(burst_plan, list):
        raw_bursts = burst_plan
    elif isinstance(schedule.get("burstWindows"), list):
        raw_bursts = schedule["burstWindows"]

    for b in raw_bursts:
        bursts_out.append({
            "startMs": int(b.get("startMs", 0)),
            "endMs": int(b.get("endMs", 0)),
            "mode": str(b.get("mode", "allowed")).lower(),
            "phaseId": b.get("phaseId"),
            "action": b.get("action") or "",
            "reason": b.get("reason") or "",
            "origin": b.get("origin") or "auto",
            "locked": bool(b.get("locked", False)),
        })

    def format_action_entry(entry: Any) -> str:
        if isinstance(entry, str):
            return entry
        if isinstance(entry, dict):
            return str(
                entry.get("name")
                or entry.get("mutationKey")
                or entry.get("hotkeyKey")
                or entry.get("entry")
                or entry.get("kind")
                or ""
            )
        return ""

    def format_mitigation_label(entry: dict[str, Any]) -> str:
        direct = entry.get("command") or entry.get("setting") or entry.get("hotkey")
        if direct:
            return str(direct)
        act = entry.get("action")
        if act is not None:
            formatted = format_action_entry(act)
            if formatted:
                return formatted
        acts = entry.get("actions")
        if isinstance(acts, list) and acts:
            parts = [p for p in (format_action_entry(a) for a in acts) if p]
            if parts:
                return ", ".join(parts)
        return str(entry.get("actionKey") or entry.get("id") or "mitigation")

    mitigations_out: list[dict[str, Any]] = []
    for m in (job_doc or {}).get("mitigationPlan") or []:
        ev_id = str(m.get("eventId", ""))
        if ev_id in event_ref_map:
            phase_id, phase_start, ev_offset = event_ref_map[ev_id]
            if m.get("phaseId"):
                phase_id = str(m["phaseId"])
                phase_start = starts.get(phase_id, phase_start)
        else:
            phase_id = str(m.get("phaseId") or "global")
            phase_start = starts.get(phase_id, 0)
            ev_offset = int(m.get("offsetMs") or 0)
        offset_ms = int(m.get("offsetMs") if m.get("offsetMs") is not None else ev_offset)
        lead_ms = int(m.get("leadMs") or 0)
        trig_local = max(0, offset_ms - lead_ms)
        abs_trig = phase_start + trig_local
        abs_impact = phase_start + offset_ms
        cmd = format_mitigation_label(m)
        mitigations_out.append({
            "id": m.get("id") or ev_id,
            "eventId": ev_id,
            "phaseId": phase_id,
            "triggerMs": abs_trig,
            "impactMs": max(abs_trig + 500, abs_impact),
            "leadMs": lead_ms,
            "command": str(cmd),
            "actionKey": m.get("actionKey") or "",
            "origin": m.get("origin") or "auto",
            "locked": bool(m.get("locked", False)),
        })

    return {
        "title": title,
        "encounterId": enc_id,
        "acrId": acr_id,
        "lengthMs": length_ms,
        "phases": phases_out,
        "windows": windows_out,
        "events": sorted(events_out, key=lambda x: (x["absMs"], x["id"])),
        "bursts": bursts_out,
        "mitigations": mitigations_out,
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
  }
  * { box-sizing: border-box; }
  body { margin: 0; font-family: system-ui, -apple-system, Segoe UI, Roboto, sans-serif; background: var(--bg); color: var(--text); }
  header { padding: 14px 20px; border-bottom: 1px solid var(--border); background: var(--panel); display: flex; flex-wrap: wrap; gap: 16px; align-items: center; justify-content: space-between; }
  h1 { margin: 0; font-size: 18px; font-weight: 600; }
  .meta { display: flex; gap: 12px; flex-wrap: wrap; font-size: 12px; color: var(--muted); }
  .pill { background: var(--panel2); border: 1px solid var(--border); padding: 3px 9px; border-radius: 999px; }
  .controls { padding: 10px 20px; border-bottom: 1px solid var(--border); display: flex; flex-wrap: wrap; gap: 12px; align-items: center; background: var(--panel2); font-size: 13px; }
  .controls input, .controls select { background: var(--bg); color: var(--text); border: 1px solid var(--border); border-radius: 6px; padding: 4px 8px; }
  .gantt-wrap { overflow-x: auto; border-bottom: 1px solid var(--border); background: #0b1120; position: relative; }
  .gantt-inner { min-width: 100%; position: relative; }
  .track { display: flex; border-bottom: 1px solid #1e293b; min-height: 44px; align-items: stretch; }
  .track-label { width: 140px; min-width: 140px; padding: 8px 12px; background: var(--panel); border-right: 1px solid var(--border); font-size: 12px; font-weight: 600; color: var(--muted); position: sticky; left: 0; z-index: 5; display: flex; align-items: center; }
  .track-lane { position: relative; flex: 1; min-height: 44px; }
  .ruler { height: 26px; min-height: 26px; background: #0f172a; border-bottom: 1px solid var(--border); }
  .tick { position: absolute; top: 0; bottom: 0; border-left: 1px solid #1e293b; font-size: 10px; color: var(--muted); padding: 4px 0 0 4px; pointer-events: none; }
  .bar { position: absolute; top: 7px; height: 28px; border-radius: 5px; padding: 0 6px; font-size: 11px; line-height: 28px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; cursor: pointer; border: 1px solid rgba(255,255,255,0.18); }
  .bar:hover { filter: brightness(1.18); z-index: 4; }
  .bar-phase { background: rgba(56,189,248,0.22); border-color: #38bdf8; color: #bae6fd; }
  .bar-window { background: rgba(245,158,11,0.28); border-color: #f59e0b; color: #fde68a; }
  .bar-burst-allowed { background: rgba(34,197,94,0.28); border-color: #22c55e; color: #bbf7d0; }
  .bar-burst-forbidden { background: rgba(239,68,68,0.28); border-color: #ef4444; color: #fecaca; }
  .bar-mit { background: rgba(168,85,247,0.32); border-color: #a855f7; color: #e9d5ff; }
  .bar-ev-Low { background: rgba(100,116,139,0.35); border-color: #64748b; }
  .bar-ev-Medium { background: rgba(56,189,248,0.32); border-color: #38bdf8; }
  .bar-ev-High { background: rgba(245,158,11,0.38); border-color: #f59e0b; }
  .bar-ev-Lethal { background: rgba(239,68,68,0.45); border-color: #ef4444; }
  .lower { display: grid; grid-template-columns: 1fr 360px; gap: 16px; padding: 16px 20px; }
  @media (max-width: 960px) { .lower { grid-template-columns: 1fr; } }
  .card { background: var(--panel); border: 1px solid var(--border); border-radius: 8px; padding: 12px 14px; }
  .card h2 { margin: 0 0 10px 0; font-size: 14px; color: var(--accent); }
  table { width: 100%; border-collapse: collapse; font-size: 12px; }
  th, td { padding: 6px 8px; border-bottom: 1px solid var(--border); text-align: left; }
  th { color: var(--muted); font-weight: 600; }
  tr:hover td { background: rgba(56,189,248,0.08); cursor: pointer; }
  pre { margin: 0; white-space: pre-wrap; word-break: break-word; font-size: 12px; color: #cbd5e1; }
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
    <span class="pill" style="border-color:#f59e0b;">Downtime / High</span>
    <span class="pill" style="border-color:#ef4444;">Forbidden / Lethal</span>
    <span class="pill" style="border-color:#22c55e;">Burst Allowed</span>
    <span class="pill" style="border-color:#a855f7;">Mitigation</span>
  </div>
</header>
<div class="controls">
  <label>Zoom <input id="zoom" type="range" min="2" max="24" value="8" /> <span id="zoomVal">8 px/s</span></label>
  <label>Phase <select id="phaseFilter"><option value="">All phases</option></select></label>
  <label>Severity <select id="sevFilter"><option value="">All severities</option><option>Low</option><option>Medium</option><option>High</option><option>Lethal</option></select></label>
  <label>Search <input id="search" type="text" placeholder="mechanic / command..." /></label>
</div>
<div class="gantt-wrap">
  <div class="gantt-inner" id="gantt"></div>
</div>
<div class="lower">
  <div class="card">
    <h2>Mechanics &amp; Mitigations</h2>
    <div style="max-height:360px;overflow:auto;">
      <table>
        <thead><tr><th>Abs</th><th>Phase</th><th>Local</th><th>Mechanic</th><th>Kind / Damage / Severity</th><th>Mitigation</th></tr></thead>
        <tbody id="tbody"></tbody>
      </table>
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
  `<span class="pill">Mitigations: ${MODEL.mitigations.length}</span>`
].join('');

const phaseSel = document.getElementById('phaseFilter');
for (const p of MODEL.phases) {
  const opt = document.createElement('option');
  opt.value = p.id;
  opt.textContent = `${p.id} (${p.name})`;
  phaseSel.appendChild(opt);
}

const mitByEv = new Map();
for (const m of MODEL.mitigations) {
  if (!mitByEv.has(m.eventId)) mitByEv.set(m.eventId, []);
  mitByEv.get(m.eventId).push(m);
}

function inspectObj(obj) {
  document.getElementById('inspector').textContent = JSON.stringify(obj, null, 2);
}

function render() {
  const pxPerSec = Number(document.getElementById('zoom').value);
  document.getElementById('zoomVal').textContent = `${pxPerSec} px/s`;
  const phaseFilter = phaseSel.value;
  const sevFilter = document.getElementById('sevFilter').value;
  const q = document.getElementById('search').value.trim().toLowerCase();

  const laneWidth = Math.max(800, Math.ceil((MODEL.lengthMs / 1000) * pxPerSec) + 80);
  const gantt = document.getElementById('gantt');
  gantt.style.width = `${laneWidth + 140}px`;
  gantt.innerHTML = '';

  const xOf = ms => Math.round((ms / 1000) * pxPerSec);
  const wOf = (s, e) => Math.max(8, xOf(e) - xOf(s));

  // Ruler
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

  function addTrack(label, items, renderItem) {
    const row = document.createElement('div');
    row.className = 'track';
    row.innerHTML = `<div class="track-label">${esc(label)}</div><div class="track-lane"></div>`;
    const lane = row.querySelector('.track-lane');
    for (const item of items) {
      const el = renderItem(item, xOf, wOf);
      if (el) {
        el.addEventListener('click', () => inspectObj(item));
        lane.appendChild(el);
      }
    }
    gantt.appendChild(row);
  }

  addTrack('Phases', MODEL.phases.filter(p => !phaseFilter || p.id === phaseFilter), (p, x, w) => {
    const div = document.createElement('div');
    div.className = 'bar bar-phase';
    div.style.left = `${x(p.startMs)}px`;
    div.style.width = `${w(p.startMs, p.endMs)}px`;
    div.textContent = `${p.id}: ${p.name}`;
    return div;
  });

  addTrack('Downtime', MODEL.windows.filter(win => !phaseFilter || win.phaseId === phaseFilter), (win, x, w) => {
    const div = document.createElement('div');
    div.className = 'bar bar-window';
    div.style.left = `${x(win.startMs)}px`;
    div.style.width = `${w(win.startMs, win.endMs)}px`;
    div.textContent = win.targetId ? `${win.window} (${win.targetId})` : win.window;
    return div;
  });

  const filteredEvents = MODEL.events.filter(ev => {
    if (phaseFilter && ev.phaseId !== phaseFilter) return false;
    if (sevFilter && ev.severity !== sevFilter) return false;
    if (q && !(`${ev.name} ${ev.id} ${ev.kind}`.toLowerCase().includes(q))) return false;
    return true;
  });

  addTrack('Mechanics', filteredEvents, (ev, x, w) => {
    const div = document.createElement('div');
    div.className = `bar bar-ev-${ev.severity}`;
    div.style.left = `${x(ev.absMs)}px`;
    div.style.width = `${w(ev.absMs, ev.absMs + Math.max(1500, ev.castMs))}px`;
    div.textContent = `${ev.name} (${ev.severity})`;
    return div;
  });

  addTrack('Burst Plan', MODEL.bursts.filter(b => !phaseFilter || !b.phaseId || b.phaseId === phaseFilter), (b, x, w) => {
    const div = document.createElement('div');
    div.className = b.mode === 'forbidden' ? 'bar bar-burst-forbidden' : 'bar bar-burst-allowed';
    div.style.left = `${x(b.startMs)}px`;
    div.style.width = `${w(b.startMs, b.endMs)}px`;
    div.textContent = `${b.mode === 'forbidden' ? 'HOLD' : 'BURST'}${b.locked ? ' [locked]' : ''}`;
    return div;
  });

  const filteredMits = MODEL.mitigations.filter(m => {
    if (phaseFilter && m.phaseId !== phaseFilter) return false;
    if (q && !(`${m.command} ${m.eventId}`.toLowerCase().includes(q))) return false;
    return true;
  });

  addTrack('Mitigations', filteredMits, (m, x, w) => {
    const div = document.createElement('div');
    div.className = 'bar bar-mit';
    div.style.left = `${x(m.triggerMs)}px`;
    div.style.width = `${w(m.triggerMs, m.impactMs)}px`;
    div.textContent = `${m.command}${m.locked ? ' [locked]' : ''}`;
    return div;
  });

  const tbody = document.getElementById('tbody');
  tbody.innerHTML = '';
  for (const ev of filteredEvents) {
    const mits = (mitByEv.get(ev.id) || []).map(m => `${m.command}${m.locked ? ' [locked]' : ''}`).join(', ') || '-';
    const tr = document.createElement('tr');
    tr.innerHTML = `<td>${fmt(ev.absMs)}</td><td>${esc(ev.phaseId)}</td><td>${fmt(ev.localOffsetMs)}</td><td>${esc(ev.name)}</td><td>${esc(ev.kind)} / ${esc(ev.damageType)} / ${esc(ev.severity)}</td><td>${esc(mits)}</td>`;
    tr.addEventListener('click', () => inspectObj({ event: ev, mitigations: mitByEv.get(ev.id) || [] }));
    tbody.appendChild(tr);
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

    if not enc_path and not job_path:
        print("error: provide --encounter <path>, --job <path>, or an input file.", file=sys.stderr)
        return 2

    enc_doc = None
    job_doc = None

    if enc_path:
        p = Path(enc_path)
        if not p.is_file():
            print(f"error: file not found: {enc_path}", file=sys.stderr)
            return 2
        loaded = json.loads(p.read_text(encoding="utf-8-sig"))
        if not args.encounter and loaded.get("kind") == "job" and not loaded.get("schedule"):
            job_doc = loaded
        else:
            enc_doc = loaded
            if loaded.get("acrId") and not job_path:
                job_doc = loaded

    if job_path:
        jp = Path(job_path)
        if not jp.is_file():
            print(f"error: job file not found: {job_path}", file=sys.stderr)
            return 2
        job_doc = json.loads(jp.read_text(encoding="utf-8-sig"))

    model = build_timeline_model(enc_doc, job_doc)
    html_text = render_html(model)

    if args.out:
        out_path = Path(args.out)
    else:
        base = Path(job_path or enc_path or "timeline.json")
        out_path = base.with_suffix(".html")

    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(html_text, encoding="utf-8")
    print(f"OK   rendered {out_path} (events={len(model['events'])}, bursts={len(model['bursts'])}, mitigations={len(model['mitigations'])})")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
