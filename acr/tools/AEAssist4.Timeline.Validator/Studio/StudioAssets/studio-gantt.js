(() => {
  'use strict';

  const S = window.Studio;
  const LABEL_W = 174;
  const LANE_PAD_R = 28;

  S.getSchedule = () => (S.state.encounterDoc && S.state.encounterDoc.schedule) || (S.state.jobDoc && S.state.jobDoc.schedule) || null;
  S.getPhases = () => { const sc = S.getSchedule(); return (sc && sc.phaseGraph && Array.isArray(sc.phaseGraph.phases)) ? sc.phaseGraph.phases : []; };
  S.getPhaseById = phaseId => S.getPhases().find(p => p && p.id === phaseId) || null;
  S.getBurstArray = () => {
    if (!S.state.jobDoc || !S.state.jobDoc.burstPlan) return null;
    if (Array.isArray(S.state.jobDoc.burstPlan)) return S.state.jobDoc.burstPlan;
    if (Array.isArray(S.state.jobDoc.burstPlan.windows)) return S.state.jobDoc.burstPlan.windows;
    return null;
  };

  S.estimatePhaseDuration = function (phase) {
    if (!phase) return 60000;
    let maxEv = 0;
    for (const ev of (phase.events || [])) maxEv = Math.max(maxEv, Number(ev.offsetMs || 0) + Math.max(2000, Number(ev.castMs || 0)));
    let maxWin = 0;
    for (const w of (phase.windows || [])) maxWin = Math.max(maxWin, Number(w.offsetMs || 0) + Number(w.durationMs || 0));
    let maxTime = 0;
    for (const tr of (phase.transitions || [])) {
      const trig = tr.trigger || {};
      if (String(trig.kind || '').toLowerCase() === 'time') maxTime = Math.max(maxTime, Number(trig.atMs || 0));
    }
    let maxSync = 0;
    for (const sp of (phase.syncPoints || [])) maxSync = Math.max(maxSync, Number(sp.expectedOffsetMs || 0) + Number(sp.windowAfterMs || 0));
    return Math.max(15000, maxEv, maxWin, maxTime, maxSync);
  };

  function enumerateLinearPaths(pg, durations) {
    if (!pg || !Array.isArray(pg.phases) || pg.phases.length === 0) return [];
    const byId = {};
    for (const p of pg.phases) { if (p && p.id) byId[p.id] = p; }
    const startId = pg.initialPhaseId && byId[pg.initialPhaseId] ? pg.initialPhaseId : pg.phases[0].id;
    const seenKeys = new Set(), results = [];

    function dfs(pid, path, visited) {
      if (results.length >= 16) return;
      const ph = byId[pid]; if (!ph) return;
      const nextTargets = [];
      for (const tr of (ph.transitions || [])) {
        if (tr.targetPhaseId && byId[tr.targetPhaseId] && !visited.has(tr.targetPhaseId) && !nextTargets.includes(tr.targetPhaseId)) nextTargets.push(tr.targetPhaseId);
      }
      if (nextTargets.length === 0) {
        const key = path.join('->');
        if (!seenKeys.has(key)) {
          seenKeys.add(key);
          const totalMs = path.reduce((acc, id) => acc + (durations[id] || 15000), 0);
          results.push({ phaseIds: path.slice(), totalMs, label: `${path.join(' → ')} (${S.fmtSec(totalMs)})` });
        }
        return;
      }
      for (const nxt of nextTargets) { visited.add(nxt); path.push(nxt); dfs(nxt, path, visited); path.pop(); visited.delete(nxt); }
    }
    dfs(startId, [startId], new Set([startId]));
    return results;
  }

  S.computeGraphMetadata = function () {
    const sched = S.getSchedule() || {}, lengthMs = Number(sched.lengthMs || 180000), pg = sched.phaseGraph;
    const starts = {}, durations = {}, order = [];
    if (pg && Array.isArray(pg.phases) && pg.phases.length > 0) {
      const byId = {};
      for (const p of pg.phases) { if (p && p.id) { byId[p.id] = p; durations[p.id] = S.estimatePhaseDuration(p); } }
      const initial = pg.initialPhaseId && byId[pg.initialPhaseId] ? pg.initialPhaseId : pg.phases[0].id;
      starts[initial] = 0;
      const queue = [initial];
      while (queue.length > 0) {
        const pid = queue.shift(), ph = byId[pid], dur = durations[pid] || 15000;
        for (const tr of (ph.transitions || [])) {
          if (tr.targetPhaseId && byId[tr.targetPhaseId] && starts[tr.targetPhaseId] === undefined) {
            starts[tr.targetPhaseId] = Math.min(lengthMs, starts[pid] + dur);
            queue.push(tr.targetPhaseId);
          }
        }
      }
      for (const p of pg.phases) { if (!p || !p.id) continue; if (starts[p.id] === undefined) starts[p.id] = 0; order.push(p); }
      if (!byId[S.state.activePhaseId]) S.state.activePhaseId = initial;
      S.state.enumeratedPaths = enumerateLinearPaths(pg, durations);
      if (S.state.selectedPathIndex >= S.state.enumeratedPaths.length) { S.state.selectedPathIndex = -1; S.state.viewMode = 'phase'; }
    } else {
      starts['global'] = 0; durations['global'] = lengthMs; S.state.activePhaseId = 'global';
      S.state.enumeratedPaths = []; S.state.selectedPathIndex = -1; S.state.viewMode = 'phase';
    }
    S.state.nominalStarts = starts; S.state.nominalDurations = durations; S.state.phaseOrder = order;
  };

  S.computeActiveViewLayout = function () {
    const sched = S.getSchedule() || {}, lengthMs = Number(sched.lengthMs || 180000), phases = S.getPhases();
    if (phases.length === 0) {
      return { isPathPreview: false, phasesToRender: [{ id: 'global', phase: null, startMs: 0, durationMs: lengthMs }], phaseStartById: { global: 0 }, allowedPhaseSet: null, viewLengthMs: Math.max(30000, lengthMs) };
    }
    if (S.state.viewMode === 'path' && S.state.selectedPathIndex >= 0 && S.state.enumeratedPaths[S.state.selectedPathIndex]) {
      const chosen = S.state.enumeratedPaths[S.state.selectedPathIndex], phaseStartById = {}, allowedPhaseSet = new Set(), phasesToRender = [];
      let cursor = 0;
      for (const pid of chosen.phaseIds) {
        const ph = S.getPhaseById(pid), dur = S.state.nominalDurations[pid] || S.estimatePhaseDuration(ph);
        phaseStartById[pid] = cursor; allowedPhaseSet.add(pid);
        phasesToRender.push({ id: pid, phase: ph, startMs: cursor, durationMs: dur });
        cursor += dur;
      }
      return { isPathPreview: true, phasesToRender, phaseStartById, allowedPhaseSet, viewLengthMs: Math.max(30000, cursor + 6000) };
    }
    const ph = S.getPhaseById(S.state.activePhaseId) || phases[0], dur = S.state.nominalDurations[ph.id] || S.estimatePhaseDuration(ph);
    return { isPathPreview: false, phasesToRender: [{ id: ph.id, phase: ph, startMs: 0, durationMs: dur }], phaseStartById: { [ph.id]: 0 }, allowedPhaseSet: new Set([ph.id]), viewLengthMs: Math.max(30000, dur + 6000) };
  };

  S.buildEventLookup = function () {
    const sched = S.getSchedule() || {}, map = {};
    for (const ev of (sched.events || [])) map[ev.id] = { ev, phaseId: ev.phaseId || 'global', phaseRef: null, offsetMs: Number(ev.offsetMs || 0) };
    for (const p of S.getPhases()) {
      for (const ev of (p.events || [])) map[ev.id] = { ev, phaseId: ev.phaseId || p.id, phaseRef: p, offsetMs: Number(ev.offsetMs || 0) };
    }
    return map;
  };

  S.formatTriggerSummary = function (trig) {
    if (!trig || typeof trig !== 'object') return 'unknown';
    const k = String(trig.kind || '').toLowerCase();
    if (k === 'time') return S.fmtSec(trig.atMs || 0);
    if (k === 'hp-below' || k === 'hpbelow') return `HP<${trig.hpPercent}%`;
    if (k === 'ability-cast' || k === 'abilitycast') return `Cast ${trig.actionId}`;
    if (k === 'action-effect' || k === 'actioneffect') return `Effect ${trig.actionId}`;
    if (k === 'actor-spawn' || k === 'actorspawn') return `Spawn ${trig.nameId || trig.entityDataId}`;
    if (k === 'targetable-changed' || k === 'targetablechanged') return trig.targetable ? 'Target+' : 'Target-';
    if (k === 'voice-line' || k === 'voiceline') return `"${String(trig.text || '').slice(0, 12)}"`;
    if (k === 'variable') return `${trig.variableName}=${trig.variableValue ?? ''}`;
    if (k === 'all' || k === 'any') return (trig.children || trig.triggers || []).map(S.formatTriggerSummary).join(k === 'all' ? ' & ' : ' | ');
    return trig.kind || 'trigger';
  };

  S.getRulePhaseAndLocalMs = function (rule) {
    const when = rule && (rule.when || rule.condition);
    if (!when) return { phaseId: 'global', localMs: 0, globalMs: 0, usesCombatElapsed: false };
    let phaseId = 'global', localMs = 0, globalMs = 0, usesCombatElapsed = false;
    const scan = n => {
      if (!n || typeof n !== 'object') return;
      if (n.kind === 'phase' && n.fact === 'PhaseId' && typeof n.value === 'string') phaseId = n.value;
      else if (n.kind === 'phase' && n.fact === 'PhaseElapsedMs') localMs = Number(n.value || 0);
      else if (n.kind === 'encounter' && n.fact === 'CombatElapsedMs') { globalMs = Number(n.value || 0); usesCombatElapsed = true; }
      if (Array.isArray(n.operands)) n.operands.forEach(scan);
      if (n.operand) scan(n.operand);
    };
    scan(when);
    return { phaseId, localMs, globalMs, usesCombatElapsed };
  };

  S.setRuleLocalMs = function (rule, newLocalMs, newAbsMs) {
    const when = rule && (rule.when || rule.condition);
    if (!when) return;
    const patch = n => {
      if (!n || typeof n !== 'object') return;
      if (n.kind === 'phase' && n.fact === 'PhaseElapsedMs') n.value = Math.max(0, Math.round(newLocalMs));
      else if (n.kind === 'encounter' && n.fact === 'CombatElapsedMs') n.value = Math.max(0, Math.round(newAbsMs));
      if (Array.isArray(n.operands)) n.operands.forEach(patch);
      if (n.operand) patch(n.operand);
    };
    patch(when);
  };

  S.getMitigationSpec = function (m, eventMap, viewLayout) {
    const evInfo = m.eventId && eventMap[m.eventId];
    const phaseId = m.phaseId || (evInfo ? evInfo.phaseId : 'global');
    const baseOffset = m.offsetMs !== undefined && m.offsetMs !== null ? Number(m.offsetMs) : (evInfo ? Number(evInfo.offsetMs || 0) : 0);
    const leadMs = Number(m.leadMs || 0);
    const localTriggerMs = Math.max(0, baseOffset - leadMs);
    const phaseStartInView = viewLayout ? (viewLayout.phaseStartById[phaseId] ?? 0) : (S.state.nominalStarts[phaseId] ?? 0);
    const plotMs = phaseStartInView + localTriggerMs;

    let actionKind = 'command', target = m.command || '';
    if (m.setting) { actionKind = 'mutation'; target = m.setting; }
    else if (m.hotkey) { actionKind = 'hotkey'; target = m.hotkey; }
    else if (m.action && typeof m.action === 'object') {
      if (m.action.kind === 'setting') { actionKind = 'mutation'; target = m.action.mutationKey || ''; }
      else if (m.action.kind === 'hotkey') { actionKind = 'hotkey'; target = m.action.hotkeyKey || ''; }
      else if (m.action.kind === 'script') { actionKind = 'script'; target = m.action.entry || ''; }
      else if (m.action.kind === 'command') { actionKind = 'command'; target = m.action.name || ''; }
    }
    return { phaseId, baseOffset, leadMs, localTriggerMs, phaseStartInView, plotMs, actionKind, target };
  };

  S.applyActionToMitigation = function (m, actionKind, target) {
    delete m.command; delete m.setting; delete m.hotkey; delete m.action; delete m.actions;
    if (actionKind === 'command') m.command = target;
    else if (actionKind === 'mutation') m.setting = target;
    else if (actionKind === 'hotkey') m.hotkey = target;
    else if (actionKind === 'script') m.action = { kind: 'script', entry: target };
  };

  S.getRuleActionSpec = function (rule) {
    const arr = rule.then || rule.actions || [];
    const first = Array.isArray(arr) && arr.length > 0 ? arr[0] : null;
    if (!first) return { actionKind: 'command', target: '' };
    if (first.kind === 'setting') return { actionKind: 'mutation', target: first.mutationKey || '' };
    if (first.kind === 'hotkey') return { actionKind: 'hotkey', target: first.hotkeyKey || '' };
    if (first.kind === 'script') return { actionKind: 'script', target: first.entry || '' };
    return { actionKind: 'command', target: first.name || '' };
  };

  S.applyActionToRule = function (rule, actionKind, target) {
    let act;
    if (actionKind === 'mutation') act = { kind: 'setting', mutationKey: target };
    else if (actionKind === 'hotkey') act = { kind: 'hotkey', hotkeyKey: target };
    else if (actionKind === 'script') act = { kind: 'script', entry: target };
    else act = { kind: 'command', name: target };
    if (rule.then) rule.then = [act]; else rule.actions = [act];
  };

  S.getBurstLocalRange = function (b) {
    const pid = b.phaseId || 'global', nomStart = S.state.nominalStarts[pid] ?? 0;
    const dur = Math.max(500, Number(b.endMs) - Number(b.startMs));
    const localStart = (b.offsetMs !== undefined && b.offsetMs !== null) ? Number(b.offsetMs) : Math.max(0, Number(b.startMs || 0) - nomStart);
    return { phaseId: pid, localStart, dur };
  };

  S.sortPhaseEventsAndSyncMitigations = function (phase, evObj, oldOffsetMs) {
    if (!phase || !Array.isArray(phase.events)) return;
    phase.events.sort((a, b) => Number(a.offsetMs || 0) - Number(b.offsetMs || 0));
    if (evObj && S.state.jobDoc && Array.isArray(S.state.jobDoc.mitigationPlan) && oldOffsetMs !== undefined) {
      const newOffset = Number(evObj.offsetMs || 0);
      for (const m of S.state.jobDoc.mitigationPlan) {
        if (m.eventId === evObj.id && Number(m.offsetMs) === oldOffsetMs) { m.offsetMs = newOffset; S.markJobDirty(); }
      }
    }
  };

  S.sortPhaseWindows = phase => { if (phase && Array.isArray(phase.windows)) phase.windows.sort((a, b) => Number(a.offsetMs || 0) - Number(b.offsetMs || 0)); };
  S.sortBurstWindows = () => { const arr = S.getBurstArray(); if (arr) arr.sort((a, b) => Number(a.startMs || 0) - Number(b.startMs || 0)); };

  function packRows(items, gapPx = 8) {
    const sorted = items.slice().sort((a, b) => a.xStart - b.xStart || a.visualWidth - b.visualWidth);
    const rowEnds = [];
    for (const item of sorted) {
      let row = -1;
      for (let r = 0; r < rowEnds.length; r++) { if (rowEnds[r] + gapPx <= item.xStart) { row = r; break; } }
      if (row < 0) { row = rowEnds.length; rowEnds.push(0); }
      item.row = row;
      rowEnds[row] = item.xStart + item.visualWidth;
    }
    return { items: sorted, rowCount: Math.max(1, rowEnds.length) };
  }

  S.renderPhaseBar = function () {
    const { $, t, escapeHtml, fmtMs, fmtSec } = S;
    S.computeGraphMetadata();
    const phases = S.getPhases(), tabsWrap = $('phaseTabs');
    tabsWrap.innerHTML = '';

    if (phases.length === 0) {
      const chip = document.createElement('span'); chip.className = 'phase-tab active'; chip.textContent = 'global';
      tabsWrap.appendChild(chip);
      $('btnAddPhase').disabled = !S.state.encounterDoc; $('btnEditPhase').disabled = true;
      $('pathPreviewSelect').innerHTML = `<option value="">${escapeHtml(t('view.single'))}</option>`;
      $('phaseTopoRow').style.display = 'none';
      return;
    }
    $('btnAddPhase').disabled = !S.state.encounterDoc; $('btnEditPhase').disabled = !S.state.encounterDoc;

    for (const p of phases) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'phase-tab' + (S.state.viewMode === 'phase' && S.state.activePhaseId === p.id ? ' active' : '');
      const durS = Math.round((S.state.nominalDurations[p.id] || S.estimatePhaseDuration(p)) / 1000);
      btn.innerHTML = `<span>${escapeHtml(p.id)}</span><span class="dur">${durS}s</span>`;
      btn.title = p.name || p.id;
      btn.onclick = () => S.switchToPhase(p.id);
      tabsWrap.appendChild(btn);
    }

    const pathSel = $('pathPreviewSelect');
    pathSel.innerHTML = `<option value="">${escapeHtml(t('view.single'))}</option>`;
    S.state.enumeratedPaths.forEach((p, idx) => {
      const opt = document.createElement('option'); opt.value = String(idx); opt.textContent = `${t('view.pathPrefix')}${p.label}`; pathSel.appendChild(opt);
    });
    pathSel.value = S.state.viewMode === 'path' && S.state.selectedPathIndex >= 0 ? String(S.state.selectedPathIndex) : '';

    const topoRow = $('phaseTopoRow');
    if (S.state.viewMode !== 'phase') {
      topoRow.style.display = 'flex';
      const chosen = S.state.enumeratedPaths[S.state.selectedPathIndex];
      topoRow.innerHTML = `<div class="flow-side"><span class="flow-lbl">${escapeHtml(t('flow.pathBanner'))}</span><span>${escapeHtml(chosen ? chosen.label : '')}</span></div>
        <div class="flow-side"><span>${escapeHtml(t('flow.pathHint'))}</span></div>`;
      return;
    }

    const activePh = S.getPhaseById(S.state.activePhaseId);
    if (!activePh) { topoRow.style.display = 'none'; return; }

    topoRow.style.display = 'flex'; topoRow.innerHTML = '';
    const leftGroup = document.createElement('div'); leftGroup.className = 'flow-side';
    const inLbl = document.createElement('span'); inLbl.className = 'flow-lbl'; inLbl.textContent = t('flow.in');
    leftGroup.appendChild(inLbl);

    const sched = S.getSchedule(), isInitial = sched && sched.phaseGraph && sched.phaseGraph.initialPhaseId === activePh.id;
    if (isInitial) {
      const initPill = document.createElement('span'); initPill.className = 'status-pill'; initPill.textContent = t('flow.initial');
      leftGroup.appendChild(initPill);
    }

    const incoming = [];
    for (const p of phases) {
      for (const tr of (p.transitions || [])) {
        if (tr.targetPhaseId === activePh.id && !incoming.some(x => x.fromId === p.id)) incoming.push({ fromId: p.id, trigger: tr.trigger });
      }
    }
    for (const inc of incoming) {
      const chip = document.createElement('button'); chip.type = 'button'; chip.className = 'flow-chip in-chip';
      chip.textContent = `${inc.fromId} (${S.formatTriggerSummary(inc.trigger)})`;
      chip.onclick = () => S.switchToPhase(inc.fromId);
      leftGroup.appendChild(chip);
    }
    if (!isInitial && incoming.length === 0) {
      const warn = document.createElement('span'); warn.style.color = '#fca5a5'; warn.textContent = t('flow.unreachable');
      leftGroup.appendChild(warn);
    }

    const durSpan = document.createElement('span'); durSpan.style.marginLeft = '6px';
    durSpan.textContent = `${t('flow.local')} 00:00.00 ~ ${fmtMs(S.state.nominalDurations[activePh.id] || S.estimatePhaseDuration(activePh))}`;
    leftGroup.appendChild(durSpan);

    const rightGroup = document.createElement('div'); rightGroup.className = 'flow-side';
    const outLbl = document.createElement('span'); outLbl.className = 'flow-lbl'; outLbl.textContent = t('flow.out');
    rightGroup.appendChild(outLbl);

    (activePh.transitions || []).forEach((tr, idx) => {
      const chip = document.createElement('div'), key = `transition:${activePh.id}:${idx}`;
      chip.className = 'flow-chip' + (S.state.selected && S.state.selected.key === key ? ' selected' : '');
      chip.innerHTML = `<span>→ ${escapeHtml(tr.targetPhaseId)} (${escapeHtml(S.formatTriggerSummary(tr.trigger))})</span>`;
      chip.onclick = () => S.selectItem({ lane: 'transition', phaseId: activePh.id, index: idx, key });
      const jump = document.createElement('span'); jump.className = 'jump-mini'; jump.textContent = '↗';
      jump.onclick = ev => { ev.stopPropagation(); S.switchToPhase(tr.targetPhaseId); };
      chip.appendChild(jump);
      rightGroup.appendChild(chip);
    });

    const addTrBtn = document.createElement('button'); addTrBtn.type = 'button'; addTrBtn.className = 'xs'; addTrBtn.textContent = t('flow.addTrans');
    addTrBtn.onclick = () => S.addNodeByKind('transition');
    rightGroup.appendChild(addTrBtn);
    rightGroup.appendChild(S.makeHelpBtn('phaseFlow'));

    topoRow.appendChild(leftGroup); topoRow.appendChild(rightGroup);
  };

  S.switchToPhase = function (phaseId) {
    if (!S.getPhaseById(phaseId)) return;
    S.state.viewMode = 'phase'; S.state.selectedPathIndex = -1; S.state.activePhaseId = phaseId;
    S.renderWorkspace();
    if (!S.state.userZoomManual) requestAnimationFrame(() => S.fitZoomToViewport(true));
  };

  S.fitZoomToViewport = function (autoClamp = false) {
    const viewLayout = S.computeActiveViewLayout();
    const availW = Math.max(360, S.$('ganttWrap').clientWidth - LABEL_W - LANE_PAD_R);
    const raw = availW / (viewLayout.viewLengthMs / 1000);
    const minZ = autoClamp ? 5 : 4, maxZ = autoClamp ? 16 : 36;
    const fitted = Math.max(minZ, Math.min(maxZ, Math.floor(raw * 2) / 2));
    S.$('zoomSlider').value = String(fitted);
    S.renderGantt();
  };

  S.renderGantt = function () {
    const { $, t, enumLabel, escapeHtml, fmtMs, fmtRulerTick, fmtSec } = S;
    S.computeGraphMetadata();
    const viewLayout = S.computeActiveViewLayout();
    const { isPathPreview, phasesToRender, phaseStartById, allowedPhaseSet, viewLengthMs } = viewLayout;

    const pxPerSec = Number($('zoomSlider').value);
    $('zoomLabel').textContent = `${pxPerSec} px/s`;

    const minLaneW = Math.max(420, $('ganttWrap').clientWidth - LABEL_W);
    const contentLaneW = Math.ceil((viewLengthMs / 1000) * pxPerSec) + LANE_PAD_R;
    const laneWidth = Math.max(minLaneW, contentLaneW);
    const gantt = $('ganttInner');
    gantt.style.width = `${laneWidth + LABEL_W}px`;
    gantt.innerHTML = '';

    const xOf = ms => Math.max(0, Math.round((ms / 1000) * pxPerSec));
    const stepMs = pxPerSec >= 18 ? 5000 : pxPerSec >= 9 ? 10000 : 30000;

    const hoverGuide = document.createElement('div'); hoverGuide.className = 'hover-guide';
    const hoverTimeTag = document.createElement('div'); hoverTimeTag.className = 'hover-time-tag';

    const ruler = document.createElement('div');
    ruler.className = 'track ruler';
    const rulerTitle = isPathPreview ? t('track.rulerPath') : `${t('track.rulerPhase')}${phasesToRender[0].id}`;
    ruler.innerHTML = `<div class="track-label"><div class="track-label-main"><span class="track-label-title">${escapeHtml(rulerTitle)}</span></div></div><div class="track-lane"></div>`;
    const rLane = ruler.querySelector('.track-lane');
    for (let tMs = 0; tMs <= viewLengthMs; tMs += stepMs) {
      const tick = document.createElement('div'); tick.className = 'tick'; tick.style.left = `${xOf(tMs)}px`; tick.textContent = fmtRulerTick(tMs); rLane.appendChild(tick);
    }
    rLane.appendChild(hoverTimeTag);
    gantt.appendChild(ruler);
    gantt.appendChild(hoverGuide);

    if (isPathPreview) {
      const pRow = document.createElement('div'); pRow.className = 'track phase-header-track';
      pRow.innerHTML = `<div class="track-label"><div class="track-label-main"><span class="track-label-title">${escapeHtml(t('track.phaseHeader'))}</span></div></div><div class="track-lane"></div>`;
      const pLane = pRow.querySelector('.track-lane');
      for (const seg of phasesToRender) {
        const blk = document.createElement('div'); blk.className = 'phase-header-block';
        blk.style.left = `${xOf(seg.startMs)}px`;
        blk.style.width = `${Math.max(28, xOf(seg.startMs + seg.durationMs) - xOf(seg.startMs) - 3)}px`;
        blk.textContent = `${seg.id}${seg.phase && seg.phase.name ? ` · ${seg.phase.name}` : ''}`;
        blk.onclick = () => S.switchToPhase(seg.id);
        pLane.appendChild(blk);
      }
      gantt.appendChild(pRow);
    }

    function resolvePhaseForPlotMs(ms) {
      if (!isPathPreview) return phasesToRender[0];
      for (const seg of phasesToRender) { if (ms >= seg.startMs && ms <= seg.startMs + seg.durationMs) return seg; }
      return phasesToRender[0];
    }

    function createLane(title, subtitle, helpKey, addKind) {
      const row = document.createElement('div'); row.className = 'track';
      row.innerHTML = `<div class="track-label">
        <div class="track-label-main">
          <div class="track-title-row">
            <span class="track-label-title">${escapeHtml(title)}</span>
            ${helpKey ? `<button type="button" class="help-q" data-help="${helpKey}">?</button>` : ''}
          </div>
          <span class="track-label-sub">${escapeHtml(subtitle)}</span>
        </div>
        ${addKind ? `<button type="button" class="track-add-btn" title="+">+</button>` : ''}
      </div><div class="track-lane"></div>`;
      if (addKind) row.querySelector('.track-add-btn').onclick = () => S.addNodeByKind(addKind);
      const lane = row.querySelector('.track-lane');
      for (let tMs = stepMs; tMs <= viewLengthMs; tMs += stepMs) {
        const gl = document.createElement('div'); gl.className = 'grid-line'; gl.style.left = `${xOf(tMs)}px`; lane.appendChild(gl);
      }
      if (isPathPreview) {
        for (let i = 1; i < phasesToRender.length; i++) {
          const bnd = document.createElement('div'); bnd.className = 'phase-boundary'; bnd.style.left = `${xOf(phasesToRender[i].startMs)}px`; lane.appendChild(bnd);
        }
      }
      if (addKind) {
        lane.addEventListener('dblclick', ev => {
          if (ev.target !== lane) return;
          const rect = lane.getBoundingClientRect();
          const plotMs = Math.max(0, Math.round((((ev.clientX - rect.left) / pxPerSec) * 1000) / 100) * 100);
          const seg = resolvePhaseForPlotMs(plotMs);
          S.addNodeByKind(addKind, Math.max(0, plotMs - seg.startMs), seg.id);
        });
      }
      gantt.appendChild(row);
      return lane;
    }

    gantt.onmousemove = ev => {
      const rect = rLane.getBoundingClientRect(), x = ev.clientX - rect.left;
      if (x < 0 || x > laneWidth) { hoverGuide.style.display = 'none'; hoverTimeTag.style.display = 'none'; return; }
      const ms = Math.max(0, Math.round(((x / pxPerSec) * 1000) / 100) * 100);
      hoverGuide.style.left = `${LABEL_W + x}px`; hoverGuide.style.display = 'block';
      hoverTimeTag.style.left = `${Math.max(20, x)}px`; hoverTimeTag.textContent = fmtMs(ms); hoverTimeTag.style.display = 'block';
    };
    gantt.onmouseleave = () => { hoverGuide.style.display = 'none'; hoverTimeTag.style.display = 'none'; };

    const sched = S.getSchedule() || {}, eventMap = S.buildEventLookup(), profile = S.getActiveProfile();

    // Downtime Lane
    const windowItems = [];
    if (S.getPhases().length === 0) {
      (sched.segments || []).forEach((seg, idx) => {
        const xStart = xOf(Number(seg.startMs || 0)), exactW = Math.max(18, xOf(Number(seg.endMs || 0)) - xStart);
        const text = `${enumLabel('windowKind', seg.window || 'untargetable')}`;
        windowItems.push({ kind: 'segment', idx, seg, phase: null, plotStartMs: Number(seg.startMs || 0), xStart, exactW, visualWidth: Math.max(exactW, Math.min(180, text.length * 7 + 18)), text });
      });
    } else {
      for (const segPhase of phasesToRender) {
        const ph = segPhase.phase; if (!ph) continue;
        (ph.windows || []).forEach((w, idx) => {
          const s = segPhase.startMs + Number(w.offsetMs || 0), e = s + Number(w.durationMs || 0);
          const xStart = xOf(s), exactW = Math.max(18, xOf(e) - xStart);
          const text = `${enumLabel('windowKind', w.window || 'untargetable')}${w.targetId ? ` (${w.targetId})` : ''}`;
          windowItems.push({ kind: 'phaseWindow', idx, w, phase: ph, phaseStart: segPhase.startMs, plotStartMs: s, xStart, exactW, visualWidth: Math.max(exactW, Math.min(180, text.length * 7 + 18)), text });
        });
      }
    }
    const laneWin = createLane(t('track.winTitle'), t('track.winSub'), 'trackWin', S.state.encounterDoc ? 'window' : null);
    const packedWin = packRows(windowItems, 8);
    laneWin.style.height = `${packedWin.rowCount * 28 + 8}px`;
    for (const item of packedWin.items) {
      const key = item.kind === 'segment' ? `window:global:${item.idx}` : `window:${item.phase.id}:${item.idx}`;
      const bar = document.createElement('div');
      bar.className = `bar draggable bar-window${S.state.selected && S.state.selected.key === key ? ' selected' : ''}`;
      bar.style.top = `${4 + item.row * 28}px`; bar.style.left = `${item.xStart}px`; bar.style.width = `${item.exactW}px`;
      bar.innerHTML = `<span class="bar-lbl">${escapeHtml(item.text)}</span>`;
      attachDragAndSelect(bar, () => ({ lane: 'window', phaseId: item.phase ? item.phase.id : 'global', index: item.idx, key: `window:${item.phase ? item.phase.id : 'global'}:${item.idx}` }), () => item.plotStartMs, newPlotMs => {
        if (item.kind === 'segment') {
          const dur = Math.max(500, Number(item.seg.endMs) - Number(item.seg.startMs));
          item.seg.startMs = Math.max(0, newPlotMs); item.seg.endMs = item.seg.startMs + dur;
          (sched.segments || []).sort((a, b) => a.startMs - b.startMs); item.idx = (sched.segments || []).indexOf(item.seg);
        } else {
          item.w.offsetMs = Math.max(0, newPlotMs - item.phaseStart); S.sortPhaseWindows(item.phase); item.idx = item.phase.windows.indexOf(item.w);
        }
        S.markEncounterDirty();
      });
      laneWin.appendChild(bar);
    }

    // Boss Events Lane
    const eventItems = [];
    for (const segPhase of phasesToRender) {
      const ph = segPhase.phase, list = ph ? (ph.events || []) : (sched.events || []);
      list.forEach((ev, idx) => {
        const plotMs = segPhase.startMs + Number(ev.offsetMs || 0), castMs = Math.max(0, Number(ev.castMs || 0));
        const xStart = xOf(plotMs), castW = Math.max(6, xOf(plotMs + castMs) - xStart), label = `${ev.name || ev.id}`;
        eventItems.push({ ev, idx, phase: ph, phaseId: segPhase.id, phaseStart: segPhase.startMs, plotMs, castW, xStart, visualWidth: Math.max(castW, Math.min(180, Math.max(84, label.length * 7 + 20))), label });
      });
    }
    const laneEv = createLane(t('track.evTitle'), t('track.evSub'), 'trackEv', S.state.encounterDoc ? 'event' : null);
    const packedEv = packRows(eventItems, 8);
    laneEv.style.height = `${packedEv.rowCount * 28 + 8}px`;
    for (const segPhase of phasesToRender) {
      if (!segPhase.phase) continue;
      for (const tr of (segPhase.phase.transitions || [])) {
        if (String((tr.trigger || {}).kind || '').toLowerCase() === 'time') {
          const g = document.createElement('div'); g.className = 'time-guide'; g.style.left = `${xOf(segPhase.startMs + Number(tr.trigger.atMs || 0))}px`; laneEv.appendChild(g);
        }
      }
    }
    for (const item of packedEv.items) {
      const ev = item.ev, key = `event:${ev.id}`;
      const bar = document.createElement('div');
      bar.className = `bar draggable bar-ev-${ev.severity || 'Medium'}${S.state.selected && S.state.selected.key === key ? ' selected' : ''}`;
      bar.style.top = `${4 + item.row * 28}px`; bar.style.left = `${item.xStart}px`; bar.style.width = `${item.visualWidth}px`;
      bar.innerHTML = `<div class="cast-fill" style="width:${Math.min(item.visualWidth, item.castW)}px;"></div><span class="bar-lbl">${escapeHtml(item.label)}</span>`;
      bar.title = `${ev.name || ev.id} [${enumLabel('eventKind', ev.kind || 'Mechanic')}] @ ${fmtMs(item.plotMs)}`;
      attachDragAndSelect(bar, () => ({ lane: 'event', phaseId: item.phaseId, eventId: ev.id, key }), () => item.plotMs, newPlotMs => {
        const oldOff = Number(ev.offsetMs || 0); ev.offsetMs = Math.max(0, newPlotMs - item.phaseStart);
        if (item.phase) S.sortPhaseEventsAndSyncMitigations(item.phase, ev, oldOff);
        else if (Array.isArray(sched.events)) sched.events.sort((a, b) => Number(a.offsetMs || 0) - Number(b.offsetMs || 0));
        S.markEncounterDirty();
      });
      laneEv.appendChild(bar);
    }

    // Encounter Mode Transitions Lane
    if (S.state.editMode === 'encounter' && S.getPhases().length > 0) {
      const trItems = [];
      for (const segPhase of phasesToRender) {
        const ph = segPhase.phase; if (!ph) continue;
        (ph.transitions || []).forEach((tr, idx) => {
          const trig = tr.trigger || {}, localAt = String(trig.kind || '').toLowerCase() === 'time' ? Number(trig.atMs || 0) : Math.max(0, segPhase.durationMs - 6000);
          const plotMs = segPhase.startMs + localAt, text = `→ ${tr.targetPhaseId} (${S.formatTriggerSummary(trig)})`;
          trItems.push({ ph, idx, tr, plotMs, xStart: xOf(plotMs), visualWidth: Math.min(220, Math.max(100, text.length * 7 + 16)), text });
        });
      }
      const laneTr = createLane(t('track.trTitle'), t('track.trSub'), 'trackTr', 'transition');
      const packedTr = packRows(trItems, 8);
      laneTr.style.height = `${packedTr.rowCount * 28 + 8}px`;
      for (const item of packedTr.items) {
        const key = `transition:${item.ph.id}:${item.idx}`, bar = document.createElement('div');
        bar.className = `bar bar-transition${S.state.selected && S.state.selected.key === key ? ' selected' : ''}`;
        bar.style.top = `${4 + item.row * 28}px`; bar.style.left = `${item.xStart}px`; bar.style.width = `${item.visualWidth}px`;
        bar.innerHTML = `<span class="bar-lbl">${escapeHtml(item.text)}</span>`;
        bar.onclick = ev => { ev.stopPropagation(); S.selectItem({ lane: 'transition', phaseId: item.ph.id, index: item.idx, key }); };
        laneTr.appendChild(bar);
      }
    }

    if (S.state.editMode !== 'combined' || !S.state.jobDoc) return;

    // Burst Lane
    const burstArr = S.getBurstArray() || [], burstItems = [];
    burstArr.forEach((b, idx) => {
      const info = S.getBurstLocalRange(b);
      if (allowedPhaseSet && b.phaseId && !allowedPhaseSet.has(info.phaseId)) return;
      if (allowedPhaseSet && !b.phaseId && phasesToRender.length > 0) {
        const matched = phasesToRender.some(seg => Number(b.startMs || 0) >= (S.state.nominalStarts[seg.id] ?? 0) && Number(b.startMs || 0) < (S.state.nominalStarts[seg.id] ?? 0) + seg.durationMs);
        if (!matched) return;
      }
      const phaseStartInView = phaseStartById[info.phaseId] ?? 0, plotMs = phaseStartInView + info.localStart;
      const xStart = xOf(plotMs), exactW = Math.max(24, xOf(plotMs + info.dur) - xStart), isHold = String(b.mode || 'allowed').toLowerCase() === 'forbidden';
      const labelText = `${b.locked ? '🔒 ' : ''}${isHold ? t('burst.hold') : t('burst.allow')} ${fmtMs(plotMs)}`;
      burstItems.push({ b, idx, phaseId: info.phaseId, phaseStartInView, plotMs, dur: info.dur, isHold, xStart, exactW, visualWidth: Math.max(exactW, Math.min(185, labelText.length * 7 + 20)), labelText });
    });
    const laneBurst = createLane(t('track.burstTitle'), t('track.burstSub'), 'trackBurst', 'burst');
    const packedBurst = packRows(burstItems, 8);
    laneBurst.style.height = `${packedBurst.rowCount * 28 + 8}px`;
    for (const item of packedBurst.items) {
      const key = `burst:${item.idx}`, bar = document.createElement('div');
      bar.className = `bar draggable ${item.isHold ? 'bar-burst-forbidden' : 'bar-burst-allowed'}${S.state.selected && S.state.selected.key === key ? ' selected' : ''}`;
      bar.style.top = `${4 + item.row * 28}px`; bar.style.left = `${item.xStart}px`; bar.style.width = `${item.visualWidth}px`;
      bar.innerHTML = `<span class="bar-lbl">${escapeHtml(item.labelText)}</span>${item.b.origin === 'manual' ? '<span class="badge-m">M</span>' : ''}`;
      attachDragAndSelect(bar, () => ({ lane: 'burst', index: burstArr.indexOf(item.b), key: `burst:${burstArr.indexOf(item.b)}` }), () => item.plotMs, newPlotMs => {
        const newLocal = Math.max(0, newPlotMs - item.phaseStartInView), pid = item.b.phaseId || (S.getPhases().length > 0 ? item.phaseId : null);
        item.b.offsetMs = newLocal; item.b.startMs = (pid ? (S.state.nominalStarts[pid] ?? 0) : 0) + newLocal; item.b.endMs = item.b.startMs + item.dur;
        item.b.origin = 'manual'; S.sortBurstWindows(); S.markJobDirty();
      });
      laneBurst.appendChild(bar);
    }

    // Mitigation Lane (localized skill display name)
    const mits = S.state.jobDoc.mitigationPlan || [], mitItems = [];
    mits.forEach((m, idx) => {
      const spec = S.getMitigationSpec(m, eventMap, viewLayout);
      if (allowedPhaseSet && !allowedPhaseSet.has(spec.phaseId)) return;
      const dispName = S.getSkillDisplayName(spec.target, spec.actionKind, profile) || m.id || 'mit';
      const labelText = `${m.locked ? '🔒 ' : ''}${dispName}`;
      mitItems.push({ m, idx, spec, dispName, labelText, xStart: xOf(spec.plotMs), visualWidth: Math.min(185, Math.max(84, labelText.length * 8.5 + (m.origin === 'manual' ? 24 : 18))), cdMs: S.lookupCooldownMs(spec.target) });
    });
    const laneMit = createLane(t('track.mitTitle'), t('track.mitSub'), 'trackMit', 'mitigation');
    const packedMit = packRows(mitItems, 8), mitPitch = 34;
    laneMit.style.height = `${packedMit.rowCount * mitPitch + 8}px`;
    for (const item of packedMit.items) {
      const { m, idx, spec } = item, key = `mitigation:${idx}`, top = 4 + item.row * mitPitch;
      if (item.cdMs > 0) {
        const cdDiv = document.createElement('div'); cdDiv.className = 'cd-span'; cdDiv.style.top = `${top + 24}px`; cdDiv.style.left = `${item.xStart}px`;
        const maxW = Math.max(12, laneWidth - item.xStart - 6), cdW = Math.max(12, xOf(spec.plotMs + item.cdMs) - item.xStart);
        cdDiv.style.width = `${Math.min(cdW, maxW)}px`; cdDiv.title = `${item.dispName} CD: ${fmtSec(item.cdMs)}`; laneMit.appendChild(cdDiv);
      }
      const bar = document.createElement('div');
      bar.className = `bar draggable bar-mit${S.state.selected && S.state.selected.key === key ? ' selected' : ''}`;
      bar.style.top = `${top}px`; bar.style.left = `${item.xStart}px`; bar.style.width = `${item.visualWidth}px`;
      bar.title = `${item.dispName} [${spec.target}] @ ${fmtMs(spec.plotMs)}`;
      bar.innerHTML = `<span class="bar-lbl">${escapeHtml(item.labelText)}</span>${m.origin === 'manual' ? '<span class="badge-m">M</span>' : ''}`;
      attachDragAndSelect(bar, () => ({ lane: 'mitigation', index: idx, key }), () => spec.plotMs, newPlotMs => {
        m.offsetMs = Math.max(0, newPlotMs - spec.phaseStartInView) + spec.leadMs; m.origin = 'manual'; S.markJobDirty();
      });
      laneMit.appendChild(bar);
    }

    // Reactive Rules Lane
    const rules = S.state.jobDoc.rules || [], ruleItems = [];
    rules.forEach((rule, idx) => {
      const rInfo = S.getRulePhaseAndLocalMs(rule);
      if (allowedPhaseSet && rInfo.phaseId !== 'global' && !allowedPhaseSet.has(rInfo.phaseId)) return;
      const phaseStartInView = rInfo.phaseId === 'global' ? 0 : (phaseStartById[rInfo.phaseId] ?? 0);
      const plotMs = rInfo.usesCombatElapsed ? rInfo.globalMs : (phaseStartInView + rInfo.localMs), act = S.getRuleActionSpec(rule);
      const actDisp = S.getSkillDisplayName(act.target, act.actionKind, profile);
      const label = `${rule.locked ? '🔒 ' : ''}${rule.id || actDisp || `rule[${idx}]`}`;
      ruleItems.push({ rule, idx, rInfo, phaseStartInView, plotMs, act, actDisp, label, xStart: xOf(plotMs), visualWidth: Math.min(200, Math.max(94, label.length * 8 + 20)) });
    });
    const laneRule = createLane(t('track.ruleTitle'), t('track.ruleSub'), 'trackRule', 'rule');
    const packedRule = packRows(ruleItems, 8);
    laneRule.style.height = `${packedRule.rowCount * 28 + 8}px`;
    for (const item of packedRule.items) {
      const key = `rule:${item.idx}`, bar = document.createElement('div');
      bar.className = `bar draggable bar-rule${S.state.selected && S.state.selected.key === key ? ' selected' : ''}`;
      bar.style.top = `${4 + item.row * 28}px`; bar.style.left = `${item.xStart}px`; bar.style.width = `${item.visualWidth}px`;
      bar.title = `${item.actDisp} [${item.act.target}] @ ${fmtMs(item.plotMs)}`;
      bar.innerHTML = `<span class="bar-lbl">${escapeHtml(item.label)}</span>${item.rule.origin === 'manual' ? '<span class="badge-m">M</span>' : ''}`;
      attachDragAndSelect(bar, () => ({ lane: 'rule', index: item.idx, key }), () => item.plotMs, newPlotMs => {
        const localMs = Math.max(0, newPlotMs - item.phaseStartInView);
        S.setRuleLocalMs(item.rule, localMs, (S.state.nominalStarts[item.rInfo.phaseId] ?? 0) + localMs); item.rule.origin = 'manual'; S.markJobDirty();
      });
      laneRule.appendChild(bar);
    }

    if (S.state.scripts.length > 0) {
      const strip = document.createElement('div'); strip.className = 'scripts-strip';
      strip.innerHTML = `<span class="scripts-strip-lbl">${escapeHtml(t('track.scriptsLbl'))}</span>`;
      S.state.scripts.forEach((sc, idx) => {
        const key = `script:${idx}`, chip = document.createElement('button');
        chip.type = 'button'; chip.className = `script-chip${S.state.selected && S.state.selected.key === key ? ' selected' : ''}`;
        chip.textContent = `C# ${sc.relativePath}`;
        chip.onclick = ev => {
          ev.stopPropagation(); S.selectItem({ lane: 'script', index: idx, key });
          S.state.activeScriptPath = sc.relativePath; S.renderScriptsTab(); S.openDrawerTab('scripts');
        };
        strip.appendChild(chip);
      });
      gantt.appendChild(strip);
    }
  };

  function attachDragAndSelect(el, getSelection, getStartMs, applyNewMs) {
    el.addEventListener('mousedown', ev => {
      if (ev.button !== 0) return;
      ev.stopPropagation();
      const pxPerSec = Number(S.$('zoomSlider').value), startX = ev.clientX, origMs = getStartMs();
      let dragged = false, pushed = false, lastAppliedMs = null, pendingRaf = 0;
      const flushDragFrame = () => {
        pendingRaf = 0;
        S.renderGantt(); S.renderInspector();
      };
      const onMove = mv => {
        const dx = mv.clientX - startX;
        if (!dragged && Math.abs(dx) < 4) return;
        const nextMs = Math.max(0, Math.round((origMs + (dx / pxPerSec) * 1000) / 100) * 100);
        if (nextMs === lastAppliedMs) return;
        if (!pushed) { S.pushUndo(); pushed = true; }
        dragged = true; lastAppliedMs = nextMs;
        applyNewMs(nextMs);
        S.state.selected = getSelection();
        if (!pendingRaf) pendingRaf = requestAnimationFrame(flushDragFrame);
      };
      const onUp = () => {
        window.removeEventListener('mousemove', onMove); window.removeEventListener('mouseup', onUp);
        if (pendingRaf) { cancelAnimationFrame(pendingRaf); pendingRaf = 0; }
        if (!dragged) S.selectItem(getSelection());
        else S.renderWorkspace();
      };
      window.addEventListener('mousemove', onMove); window.addEventListener('mouseup', onUp);
    });
  }

  S.selectItem = function (sel, scrollGantt = false) {
    S.state.selected = sel;
    S.renderPhaseBar();
    S.renderGantt();
    S.renderInspector();
    S.renderTimelineTable();
    if (scrollGantt && sel) {
      const ms = S.getPlotMsForSelection(sel);
      if (ms !== null) S.scrollGanttToMs(ms);
    }
  };

  S.getPlotMsForSelection = function (sel) {
    const viewLayout = S.computeActiveViewLayout(), sched = S.getSchedule() || {};
    if (sel.lane === 'event') {
      const info = S.buildEventLookup()[sel.eventId];
      return info ? ((viewLayout.phaseStartById[info.phaseId] ?? 0) + info.offsetMs) : null;
    }
    if (sel.lane === 'window') {
      const ph = sel.phaseId !== 'global' ? S.getPhaseById(sel.phaseId) : null;
      const w = ph ? (ph.windows || [])[sel.index] : ((sched.segments || [])[sel.index]);
      return w ? (ph ? (viewLayout.phaseStartById[ph.id] ?? 0) + Number(w.offsetMs || 0) : Number(w.startMs || 0)) : null;
    }
    if (sel.lane === 'burst') {
      const b = (S.getBurstArray() || [])[sel.index];
      if (!b) return null;
      const info = S.getBurstLocalRange(b);
      return (viewLayout.phaseStartById[info.phaseId] ?? 0) + info.localStart;
    }
    if (sel.lane === 'mitigation' && S.state.jobDoc) {
      const m = (S.state.jobDoc.mitigationPlan || [])[sel.index];
      return m ? S.getMitigationSpec(m, S.buildEventLookup(), viewLayout).plotMs : null;
    }
    if (sel.lane === 'rule' && S.state.jobDoc) {
      const r = (S.state.jobDoc.rules || [])[sel.index];
      if (!r) return null;
      const rInfo = S.getRulePhaseAndLocalMs(r);
      return rInfo.usesCombatElapsed ? rInfo.globalMs : ((viewLayout.phaseStartById[rInfo.phaseId] ?? 0) + rInfo.localMs);
    }
    return null;
  };

  S.scrollGanttToMs = function (ms) {
    const pxPerSec = Number(S.$('zoomSlider').value);
    S.$('ganttWrap').scrollTo({ left: Math.max(0, Math.round((ms / 1000) * pxPerSec) - 180), behavior: 'smooth' });
  };

  S.bindMitigationToBossEvent = function (evInfo) {
    if (!S.state.jobDoc || !evInfo) return;
    S.pushUndo();
    if (!Array.isArray(S.state.jobDoc.mitigationPlan)) S.state.jobDoc.mitigationPlan = [];
    const rec = S.pickRecommendedMitigation(evInfo.ev.kind || 'Mechanic', S.getActiveProfile(), S.getActiveCapabilityManifest());
    const newIdx = S.state.jobDoc.mitigationPlan.length;
    S.state.jobDoc.mitigationPlan.push({
      id: `manual-mit-${newIdx + 1}`,
      eventId: evInfo.ev.id,
      phaseId: evInfo.phaseId === 'global' ? undefined : evInfo.phaseId,
      offsetMs: evInfo.offsetMs,
      leadMs: rec.leadMs,
      command: rec.command,
      origin: 'manual',
      locked: false
    });
    S.markJobDirty();
    S.selectItem({ lane: 'mitigation', index: newIdx, key: `mitigation:${newIdx}` }, true);
    S.showToast(S.t('toast.added'), 'ok');
  };

  S.renderTimelineTable = function () {
    const { $, t, enumLabel, escapeHtml, fmtMs, fmtSec } = S;
    const viewLayout = S.computeActiveViewLayout();
    const { phasesToRender, phaseStartById, allowedPhaseSet } = viewLayout;
    const sched = S.getSchedule() || {}, eventMap = S.buildEventLookup(), profile = S.getActiveProfile();
    const rows = [];

    for (const segPhase of phasesToRender) {
      const ph = segPhase.phase, list = ph ? (ph.events || []) : (sched.events || []);
      for (const ev of list) {
        rows.push({
          cat: 'event', key: `event:${ev.id}`, sel: { lane: 'event', phaseId: segPhase.id, eventId: ev.id, key: `event:${ev.id}` },
          plotMs: segPhase.startMs + Number(ev.offsetMs || 0), phaseId: segPhase.id,
          name: ev.name || ev.id, titleAttr: ev.id, searchExtra: ev.id,
          params: `${enumLabel('eventKind', ev.kind || 'Mechanic')} · ${enumLabel('severity', ev.severity || 'Medium')} · ${fmtSec(ev.castMs || 0)}`,
          locked: false, origin: null, evRef: { ev, phaseId: segPhase.id, offsetMs: Number(ev.offsetMs || 0) }
        });
      }
    }

    if (S.getPhases().length === 0) {
      (sched.segments || []).forEach((seg, idx) => {
        rows.push({
          cat: 'window', key: `window:global:${idx}`, sel: { lane: 'window', phaseId: 'global', index: idx, key: `window:global:${idx}` },
          plotMs: Number(seg.startMs || 0), phaseId: 'global',
          name: enumLabel('windowKind', seg.window || 'untargetable'), titleAttr: '', searchExtra: '',
          params: fmtSec(Number(seg.endMs || 0) - Number(seg.startMs || 0)),
          locked: false, origin: null
        });
      });
    } else {
      for (const segPhase of phasesToRender) {
        const ph = segPhase.phase; if (!ph) continue;
        (ph.windows || []).forEach((w, idx) => {
          rows.push({
            cat: 'window', key: `window:${ph.id}:${idx}`, sel: { lane: 'window', phaseId: ph.id, index: idx, key: `window:${ph.id}:${idx}` },
            plotMs: segPhase.startMs + Number(w.offsetMs || 0), phaseId: ph.id,
            name: enumLabel('windowKind', w.window || 'untargetable'), titleAttr: '', searchExtra: w.targetId || '',
            params: `${fmtSec(w.durationMs || 0)}${w.targetId ? ` (${w.targetId})` : ''}`,
            locked: false, origin: null
          });
        });
      }
    }

    if (S.state.editMode === 'combined' && S.state.jobDoc) {
      (S.getBurstArray() || []).forEach((b, idx) => {
        const info = S.getBurstLocalRange(b);
        if (allowedPhaseSet && b.phaseId && !allowedPhaseSet.has(info.phaseId)) return;
        if (allowedPhaseSet && !b.phaseId && phasesToRender.length > 0) {
          const matched = phasesToRender.some(seg => Number(b.startMs || 0) >= (S.state.nominalStarts[seg.id] ?? 0) && Number(b.startMs || 0) < (S.state.nominalStarts[seg.id] ?? 0) + seg.durationMs);
          if (!matched) return;
        }
        const plotMs = (phaseStartById[info.phaseId] ?? 0) + info.localStart;
        const isHold = String(b.mode || 'allowed').toLowerCase() === 'forbidden';
        rows.push({
          cat: 'burst', key: `burst:${idx}`, sel: { lane: 'burst', index: idx, key: `burst:${idx}` },
          plotMs, phaseId: info.phaseId,
          name: isHold ? t('burst.hold') : t('burst.allow'), titleAttr: b.mode || '', searchExtra: '',
          params: fmtSec(info.dur),
          locked: !!b.locked, origin: b.origin || 'auto', lockObj: b
        });
      });

      (S.state.jobDoc.mitigationPlan || []).forEach((m, idx) => {
        const spec = S.getMitigationSpec(m, eventMap, viewLayout);
        if (allowedPhaseSet && !allowedPhaseSet.has(spec.phaseId)) return;
        const cdMs = S.lookupCooldownMs(spec.target);
        const disp = S.getSkillDisplayName(spec.target, spec.actionKind, profile) || m.id || 'mit';
        rows.push({
          cat: 'mitigation', key: `mitigation:${idx}`, sel: { lane: 'mitigation', index: idx, key: `mitigation:${idx}` },
          plotMs: spec.plotMs, phaseId: spec.phaseId,
          name: disp, titleAttr: spec.target, searchExtra: spec.target,
          params: `→ ${m.eventId || '-'} · ${t('table.lead')} ${fmtSec(spec.leadMs)}${cdMs > 0 ? ` · CD ${fmtSec(cdMs)}` : ''}`,
          locked: !!m.locked, origin: m.origin || 'auto', lockObj: m
        });
      });

      (S.state.jobDoc.rules || []).forEach((rule, idx) => {
        const rInfo = S.getRulePhaseAndLocalMs(rule);
        if (allowedPhaseSet && rInfo.phaseId !== 'global' && !allowedPhaseSet.has(rInfo.phaseId)) return;
        const plotMs = rInfo.usesCombatElapsed ? rInfo.globalMs : ((phaseStartById[rInfo.phaseId] ?? 0) + rInfo.localMs);
        const act = S.getRuleActionSpec(rule);
        const actDisp = S.getSkillDisplayName(act.target, act.actionKind, profile);
        rows.push({
          cat: 'rule', key: `rule:${idx}`, sel: { lane: 'rule', index: idx, key: `rule:${idx}` },
          plotMs, phaseId: rInfo.phaseId,
          name: `${rule.id || 'rule'} → ${actDisp}`, titleAttr: act.target, searchExtra: act.target,
          params: `${enumLabel('actionKind', act.actionKind)} · ${rule.repeat || 'once'}`,
          locked: !!rule.locked, origin: rule.origin || 'auto', lockObj: rule
        });
      });
    }

    rows.sort((a, b) => a.plotMs - b.plotMs);
    $('tabTableBadge').textContent = `(${rows.length})`;

    const pillsWrap = $('tableCatPills');
    pillsWrap.innerHTML = '';
    const cats = [['all', t('table.all')], ['event', t('table.catEvent')], ['window', t('table.catWindow')]];
    if (S.state.editMode === 'combined' && S.state.jobDoc) {
      cats.push(['burst', t('table.catBurst')], ['mitigation', t('table.catMit')], ['rule', t('table.catRule')]);
    } else if (!['all', 'event', 'window'].includes(S.state.tableCategory)) {
      S.state.tableCategory = 'all';
    }
    for (const [cid, clbl] of cats) {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'cat-pill' + (S.state.tableCategory === cid ? ' active' : '');
      b.textContent = clbl;
      b.onclick = () => { S.state.tableCategory = cid; S.renderTimelineTable(); };
      pillsWrap.appendChild(b);
    }

    const q = (S.state.tableQuery || '').trim().toLowerCase();
    const filtered = rows.filter(r => {
      if (S.state.tableCategory !== 'all' && r.cat !== S.state.tableCategory) return false;
      if (!q) return true;
      return `${r.name} ${r.params} ${r.phaseId} ${r.searchExtra}`.toLowerCase().includes(q);
    });

    const tbody = $('timelineTableBody');
    tbody.innerHTML = '';
    if (filtered.length === 0) {
      const tr = document.createElement('tr');
      tr.innerHTML = `<td colspan="6" style="color:var(--muted);text-align:center;padding:16px;">${escapeHtml(t('table.empty'))}</td>`;
      tbody.appendChild(tr);
      return;
    }

    const catMap = { event: ['cat-event', t('table.catEvent')], window: ['cat-window', t('table.catWindow')], burst: ['cat-burst', t('table.catBurst')], mitigation: ['cat-mitigation', t('table.catMit')], rule: ['cat-rule', t('table.catRule')] };
    for (const r of filtered) {
      const tr = document.createElement('tr');
      const isSel = S.state.selected && S.state.selected.key === r.key;
      tr.className = 'tbl-row' + (isSel ? ' selected' : '');
      const [cls, catText] = catMap[r.cat] || ['cat-event', r.cat];
      const stateBadge = r.lockObj
        ? `${r.locked ? '🔒 ' : ''}${r.origin === 'manual' ? 'M' : 'auto'}`
        : (viewLayout.isPathPreview ? r.phaseId : '-');

      tr.innerHTML = `
        <td><code>${fmtMs(r.plotMs)}</code></td>
        <td><span class="cat-badge ${cls}">${escapeHtml(catText)}</span></td>
        <td class="wrap-cell" title="${escapeHtml(r.titleAttr || '')}">${escapeHtml(r.name)}</td>
        <td class="wrap-cell" style="color:var(--muted);">${escapeHtml(r.params)}</td>
        <td>${escapeHtml(stateBadge)}</td>
        <td></td>`;

      const actCell = tr.lastElementChild;
      if (r.cat === 'event' && S.state.editMode === 'combined' && S.state.jobDoc) {
        const addMitBtn = document.createElement('button');
        addMitBtn.type = 'button'; addMitBtn.className = 'xs'; addMitBtn.textContent = t('table.addMit');
        addMitBtn.onclick = ev => { ev.stopPropagation(); S.bindMitigationToBossEvent(r.evRef); };
        actCell.appendChild(addMitBtn);
      } else if (r.lockObj) {
        const lockBtn = document.createElement('button');
        lockBtn.type = 'button'; lockBtn.className = 'xs ghost'; lockBtn.textContent = r.locked ? '🔒' : '🔓';
        lockBtn.onclick = ev => {
          ev.stopPropagation(); S.pushUndo(); r.lockObj.locked = !r.lockObj.locked; r.lockObj.origin = 'manual'; S.markJobDirty(); S.renderWorkspace();
        };
        actCell.appendChild(lockBtn);
      }

      tr.onclick = () => S.selectItem(r.sel, true);
      tbody.appendChild(tr);
    }
  };
})();
