(() => {
  'use strict';

  const S = window.Studio;

  S.renderInspector = function () {
    const { $, t, enumLabel, escapeHtml, fmtMs, msToSecVal, secToMs, deepClone } = S;
    const sel = S.state.selected, fields = $('inspForm'), empty = $('inspEmpty');
    const inspEl = document.querySelector('.inspector');
    const sameNode = sel && S.state.lastInspSelKey && (sel.key === S.state.lastInspSelKey || (S.state._keepInspScrollOnce && sel.lane === S.state.lastInspSelKey.split(':')[0]));
    const prevScroll = inspEl ? inspEl.scrollTop : 0;
    fields.innerHTML = '';

    if (!sel) {
      S.state.lastInspSelKey = null;
      S.state._keepInspScrollOnce = false;
      $('selectedBadge').textContent = t('insp.none');
      $('btnDeleteNode').disabled = true; $('btnToggleLock').disabled = true; $('btnDeselect').style.display = 'none';
      fields.style.display = 'none'; empty.style.display = 'block';

      const ph = S.getPhaseById(S.state.activePhaseId), sched = S.getSchedule();
      const evCount = ph ? (ph.events || []).length : ((sched && sched.events) || []).length;
      const winCount = ph ? (ph.windows || []).length : ((sched && sched.segments) || []).length;
      const trCount = ph ? (ph.transitions || []).length : 0;
      const mitCount = (S.state.jobDoc && Array.isArray(S.state.jobDoc.mitigationPlan))
        ? S.state.jobDoc.mitigationPlan.filter(m => !m.phaseId || m.phaseId === S.state.activePhaseId).length : 0;

      empty.innerHTML = `
        <div class="summary-card">
          <h3>${escapeHtml(t('insp.summaryTitle'))}: ${escapeHtml(ph ? (ph.name || ph.id) : S.state.activePhaseId)}</h3>
          <div class="summary-grid">
            <div class="summary-stat"><strong>${evCount}</strong>${escapeHtml(t('insp.events'))}</div>
            <div class="summary-stat"><strong>${winCount}</strong>${escapeHtml(t('insp.windows'))}</div>
            <div class="summary-stat"><strong>${trCount}</strong>${escapeHtml(t('insp.transitions'))}</div>
            <div class="summary-stat"><strong>${mitCount}</strong>${escapeHtml(t('insp.mits'))}</div>
          </div>
        </div>
        <div class="summary-card" style="margin-top:10px;">
          <h3>${escapeHtml(t('insp.tipsTitle'))}</h3>
          <ul class="tips-list">
            <li>${escapeHtml(t('insp.tip1'))}</li>
            <li>${escapeHtml(t('insp.tip2'))}</li>
            <li>${escapeHtml(t('insp.tip3'))}</li>
          </ul>
        </div>`;
      return;
    }

    empty.style.display = 'none'; fields.style.display = 'flex'; $('btnDeselect').style.display = 'inline-flex';
    $('selectedBadge').textContent = sel.key;

    const makeFieldItem = (labelKey, inputEl, helpKey = null) => {
      const box = document.createElement('div'); box.className = 'field-item';
      const lblRow = document.createElement('div'); lblRow.className = 'field-lbl-row';
      const span = document.createElement('span'); span.textContent = t(labelKey); lblRow.appendChild(span);
      if (helpKey) lblRow.appendChild(S.makeHelpBtn(helpKey));
      box.appendChild(lblRow); box.appendChild(inputEl);
      return box;
    };
    const addSingle = (labelKey, inputEl, helpKey = null, parent = fields) => parent.appendChild(makeFieldItem(labelKey, inputEl, helpKey));
    const addPair = (l1, el1, h1, l2, el2, h2, parent = fields) => {
      const row = document.createElement('div'); row.className = 'field-row-2';
      row.appendChild(makeFieldItem(l1, el1, h1)); row.appendChild(makeFieldItem(l2, el2, h2)); parent.appendChild(row);
    };
    const addCheck = (labelKey, checked, onChange, helpKey = null, parent = fields) => {
      const row = document.createElement('div'); row.className = 'field-check-row';
      const lbl = document.createElement('label'); lbl.className = 'field-check';
      const cb = document.createElement('input'); cb.type = 'checkbox'; cb.checked = !!checked; cb.onchange = () => onChange(cb.checked);
      lbl.appendChild(cb); lbl.appendChild(document.createTextNode(t(labelKey)));
      row.appendChild(lbl);
      if (helpKey) row.appendChild(S.makeHelpBtn(helpKey));
      parent.appendChild(row);
    };
    const addAdvancedSection = () => {
      const det = document.createElement('details'); det.className = 'insp-adv';
      det.open = !!S.state.inspectorAdvOpen;
      det.addEventListener('toggle', () => { S.state.inspectorAdvOpen = det.open; });
      const sum = document.createElement('summary'); sum.textContent = t('insp.advanced');
      const inner = document.createElement('div'); inner.className = 'insp-fields';
      det.appendChild(sum); det.appendChild(inner); fields.appendChild(det);
      return inner;
    };
    const mkEnumSelect = (group, values, curVal, onChange) => {
      const s = document.createElement('select');
      for (const v of values) { const o = document.createElement('option'); o.value = v; o.textContent = enumLabel(group, v); s.appendChild(o); }
      s.value = curVal; s.onchange = () => onChange(s.value); return s;
    };
    const mkSelect = (opts, cur, onChange) => {
      const s = document.createElement('select');
      for (const item of opts) { const o = document.createElement('option'); o.value = Array.isArray(item) ? item[0] : item; o.textContent = Array.isArray(item) ? item[1] : item; s.appendChild(o); }
      s.value = cur; s.onchange = () => onChange(s.value); return s;
    };
    const mkNum = (val, step, onChange) => { const i = document.createElement('input'); i.type = 'number'; i.step = String(step || 1); i.value = String(val ?? 0); i.onchange = () => onChange(Number(i.value || 0)); return i; };
    const mkSecNum = (msVal, onChangeMs, minSec = 0) => {
      const i = document.createElement('input'); i.type = 'number'; i.step = '0.01';
      if (minSec !== null && minSec !== undefined) i.min = String(minSec);
      i.value = String(msToSecVal(msVal));
      i.onchange = () => {
        const raw = i.value.trim(), parsed = Number(raw);
        if (raw === '' || !Number.isFinite(parsed)) { i.value = String(msToSecVal(msVal)); return; }
        const clampedSec = (minSec !== null && minSec !== undefined) ? Math.max(minSec, parsed) : parsed;
        onChangeMs(secToMs(clampedSec));
      };
      return i;
    };
    const mkText = (val, onChange, ro = false) => { const i = document.createElement('input'); i.type = 'text'; i.value = val ?? ''; i.readOnly = ro; if (!ro) i.onchange = () => onChange(i.value); return i; };
    const mkPhaseSelect = (cur, onChange) => mkSelect([['global', 'global'], ...S.getPhases().map(p => [p.id, p.id])], cur || 'global', onChange);

    if (sel.lane === 'event') {
      const eventMap = S.buildEventLookup(), info = eventMap[sel.eventId];
      if (!info) { S.state.selected = null; S.renderInspector(); return; }
      const ev = info.ev, sched = S.getSchedule();
      $('btnDeleteNode').disabled = false; $('btnToggleLock').disabled = true;

      addSingle('insp.name', mkText(ev.name || '', val => { S.pushUndo(); ev.name = val.trim() || undefined; S.markEncounterDirty(); S.renderWorkspace(); }));
      addPair('insp.offsetMs', mkSecNum(ev.offsetMs || 0, valMs => {
        S.pushUndo(); const oldOff = Number(ev.offsetMs || 0); ev.offsetMs = Math.max(0, Math.round(valMs));
        if (info.phaseRef) S.sortPhaseEventsAndSyncMitigations(info.phaseRef, ev, oldOff);
        else if (sched && Array.isArray(sched.events)) sched.events.sort((a, b) => a.offsetMs - b.offsetMs);
        S.markEncounterDirty(); S.renderWorkspace();
      }, 0), 'offsetMs',
      'insp.castMs', mkSecNum(ev.castMs || 0, valMs => { S.pushUndo(); ev.castMs = Math.max(0, Math.round(valMs)); S.markEncounterDirty(); S.renderWorkspace(); }, 0), null);

      addPair('insp.kind', mkEnumSelect('eventKind', S.EVENT_KINDS, ev.kind || 'Mechanic', val => { S.pushUndo(); ev.kind = val; S.markEncounterDirty(); S.renderWorkspace(); }), null,
              'insp.severity', mkEnumSelect('severity', S.SEVERITIES, ev.severity || 'Medium', val => { S.pushUndo(); ev.severity = val; S.markEncounterDirty(); S.renderWorkspace(); }), null);
      addSingle('insp.damageType', mkEnumSelect('damageType', S.DAMAGE_TYPES, ev.damageType || 'Unknown', val => { S.pushUndo(); ev.damageType = val; S.markEncounterDirty(); S.renderWorkspace(); }));

      const adv = addAdvancedSection();
      addPair('insp.id', mkText(ev.id || '', val => {
        const clean = val.trim(); if (!clean || clean === ev.id || eventMap[clean]) { S.state._keepInspScrollOnce = true; S.renderInspector(); return; }
        S.pushUndo(); const oldId = ev.id; ev.id = clean;
        if (S.state.jobDoc && Array.isArray(S.state.jobDoc.mitigationPlan)) {
          for (const m of S.state.jobDoc.mitigationPlan) { if (m.eventId === oldId) { m.eventId = clean; S.markJobDirty(); } }
        }
        S.state._keepInspScrollOnce = true;
        S.state.selected = { lane: 'event', phaseId: info.phaseId, eventId: clean, key: `event:${clean}` };
        S.markEncounterDirty(); S.renderWorkspace();
      }), null, 'insp.actionId', mkNum(ev.actionId || 0, 1, val => { S.pushUndo(); ev.actionId = Math.max(0, Math.round(val)); S.markEncounterDirty(); S.renderWorkspace(); }), null, adv);
      addPair('insp.impactMs', mkSecNum(ev.impactOffsetMs ?? ev.castMs ?? 0, valMs => { S.pushUndo(); ev.impactOffsetMs = Math.max(0, Math.round(valMs)); S.markEncounterDirty(); S.renderWorkspace(); }, 0), 'impactMs',
              'insp.tags', mkText(Array.isArray(ev.tags) ? ev.tags.join(', ') : '', val => { S.pushUndo(); const tags = val.split(',').map(s => s.trim()).filter(Boolean); if (tags.length > 0) ev.tags = tags; else delete ev.tags; S.markEncounterDirty(); S.renderWorkspace(); }), null, adv);
      addCheck('insp.skippable', !!ev.skippable, chk => { S.pushUndo(); if (chk) ev.skippable = true; else delete ev.skippable; S.markEncounterDirty(); S.renderWorkspace(); }, 'skippable', adv);
    } else if (sel.lane === 'window') {
      $('btnDeleteNode').disabled = false; $('btnToggleLock').disabled = true;
      const sched = S.getSchedule(), ph = sel.phaseId !== 'global' ? S.getPhaseById(sel.phaseId) : null;
      const w = ph ? (ph.windows || [])[sel.index] : ((sched && sched.segments) || [])[sel.index];
      if (!w) { S.state.selected = null; S.renderInspector(); return; }
      addSingle('insp.windowType', mkEnumSelect('windowKind', S.WINDOW_KINDS, S.WINDOW_KINDS.includes(w.window) ? w.window : 'untargetable', val => { S.pushUndo(); w.window = val; S.markEncounterDirty(); S.renderWorkspace(); }));
      if (ph) {
        addPair('insp.offsetMs', mkSecNum(w.offsetMs || 0, valMs => { S.pushUndo(); w.offsetMs = Math.max(0, Math.round(valMs)); S.sortPhaseWindows(ph); sel.index = ph.windows.indexOf(w); sel.key = `window:${ph.id}:${sel.index}`; S.state._keepInspScrollOnce = true; S.markEncounterDirty(); S.renderWorkspace(); }, 0), 'offsetMs',
                'insp.durationMs', mkSecNum(w.durationMs || 1000, valMs => { S.pushUndo(); w.durationMs = Math.max(100, Math.round(valMs)); S.markEncounterDirty(); S.renderWorkspace(); }, 0.1), null);
        const adv = addAdvancedSection();
        addPair('insp.phase', mkText(ph.id, () => {}, true), null, 'insp.targetId', mkText(w.targetId || '', val => { S.pushUndo(); if (val.trim()) w.targetId = val.trim(); else delete w.targetId; S.markEncounterDirty(); S.renderWorkspace(); }), null, adv);
      } else {
        addPair('insp.startMs', mkSecNum(w.startMs || 0, valMs => { S.pushUndo(); w.startMs = Math.max(0, Math.round(valMs)); if (w.endMs <= w.startMs) w.endMs = w.startMs + 1000; sched.segments.sort((a, b) => a.startMs - b.startMs); sel.index = sched.segments.indexOf(w); sel.key = `window:global:${sel.index}`; S.state._keepInspScrollOnce = true; S.markEncounterDirty(); S.renderWorkspace(); }, 0), null,
                'insp.endMs', mkSecNum(w.endMs || 1000, valMs => { S.pushUndo(); w.endMs = Math.max(w.startMs + 100, Math.round(valMs)); S.markEncounterDirty(); S.renderWorkspace(); }, 0.1), null);
      }
    } else if (sel.lane === 'transition') {
      $('btnDeleteNode').disabled = false; $('btnToggleLock').disabled = true;
      const ph = S.getPhaseById(sel.phaseId), tr = ph && (ph.transitions || [])[sel.index];
      if (!ph || !tr) { S.state.selected = null; S.renderInspector(); return; }
      addPair('insp.targetPhase', mkSelect(S.getPhases().map(p => [p.id, p.id]), tr.targetPhaseId, val => { S.pushUndo(); tr.targetPhaseId = val; S.markEncounterDirty(); S.renderWorkspace(); }), null,
              'insp.priority', mkNum(tr.priority ?? 0, 1, val => { S.pushUndo(); tr.priority = Math.round(val); S.markEncounterDirty(); S.renderWorkspace(); }), 'priority');
      const trig = tr.trigger || { kind: 'time', atMs: 60000 }, curKind = String(trig.kind || 'time').toLowerCase();
      addSingle('insp.trigKind', mkEnumSelect('trigKind', S.TRIGGER_KINDS, S.TRIGGER_KINDS.includes(curKind) ? curKind : 'time', nk => {
        S.pushUndo();
        if (nk === 'time') tr.trigger = { kind: 'time', atMs: 60000 };
        else if (nk === 'hp-below') tr.trigger = { kind: 'hp-below', hpPercent: 50 };
        else if (nk === 'ability-cast' || nk === 'action-effect') tr.trigger = { kind: nk, actionId: 1000 };
        else if (nk === 'actor-spawn') tr.trigger = { kind: 'actor-spawn', nameId: 1000 };
        else if (nk === 'targetable-changed') tr.trigger = { kind: 'targetable-changed', targetable: true };
        else if (nk === 'voice-line') tr.trigger = { kind: 'voice-line', text: 'Phase' };
        else if (nk === 'variable') tr.trigger = { kind: 'variable', variableName: 'flag', variableValue: '1' };
        else tr.trigger = { kind: nk, children: [trig.kind && trig.kind !== 'all' && trig.kind !== 'any' ? deepClone(trig) : { kind: 'hp-below', hpPercent: 50 }] };
        S.markEncounterDirty(); S.renderWorkspace();
      }), 'trigKind');

      if (curKind === 'time') addSingle('insp.offsetMs', mkSecNum(trig.atMs || 0, valMs => { S.pushUndo(); trig.atMs = Math.max(0, Math.round(valMs)); S.markEncounterDirty(); S.renderWorkspace(); }, 0), 'offsetMs');
      else if (curKind === 'hp-below' || curKind === 'hpbelow') addSingle('insp.hpPct', mkNum(trig.hpPercent ?? 50, 1, val => { S.pushUndo(); trig.hpPercent = Math.max(0, Math.min(100, val)); S.markEncounterDirty(); S.renderWorkspace(); }));
      else if (curKind === 'ability-cast' || curKind === 'abilitycast' || curKind === 'action-effect' || curKind === 'actioneffect') addSingle('insp.actionId', mkNum(trig.actionId || 0, 1, val => { S.pushUndo(); trig.actionId = Math.max(1, Math.round(val)); S.markEncounterDirty(); S.renderWorkspace(); }));
      else if (curKind === 'actor-spawn' || curKind === 'actorspawn') addSingle('insp.nameId', mkNum(trig.nameId || 0, 1, val => { S.pushUndo(); trig.nameId = Math.max(0, Math.round(val)); S.markEncounterDirty(); S.renderWorkspace(); }));
      else if (curKind === 'targetable-changed' || curKind === 'targetablechanged') addCheck('insp.targetableChk', !!trig.targetable, chk => { S.pushUndo(); trig.targetable = chk; S.markEncounterDirty(); S.renderWorkspace(); });
      else if (curKind === 'voice-line' || curKind === 'voiceline') addSingle('insp.voiceTxt', mkText(trig.text || '', val => { S.pushUndo(); trig.text = val; S.markEncounterDirty(); S.renderWorkspace(); }));
      else if (curKind === 'variable') addPair('insp.varName', mkText(trig.variableName || '', v => { S.pushUndo(); trig.variableName = v; S.markEncounterDirty(); S.renderWorkspace(); }), null, 'insp.varVal', mkText(trig.variableValue || '', v => { S.pushUndo(); trig.variableValue = v; S.markEncounterDirty(); S.renderWorkspace(); }), null);
      else {
        const ta = document.createElement('textarea'); ta.style.minHeight = '90px'; ta.style.fontFamily = 'Consolas, monospace';
        ta.value = JSON.stringify(trig, null, 2);
        ta.onchange = () => { try { S.pushUndo(); tr.trigger = JSON.parse(ta.value); S.markEncounterDirty(); S.renderWorkspace(); } catch (e) { S.showToast(t('toast.jsonErr') + e.message, 'err'); } };
        addSingle('insp.trigKind', ta);
      }
      const jumpBtn = document.createElement('button'); jumpBtn.type = 'button'; jumpBtn.textContent = `${t('insp.jumpToTarget')} (${tr.targetPhaseId})`;
      jumpBtn.onclick = () => S.switchToPhase(tr.targetPhaseId); fields.appendChild(jumpBtn);
    } else if (sel.lane === 'phase') {
      const ph = S.getPhaseById(sel.phaseId), phases = S.getPhases(), sched = S.getSchedule();
      if (!ph || !sched) { S.state.selected = null; S.renderInspector(); return; }
      $('btnDeleteNode').disabled = phases.length <= 1; $('btnToggleLock').disabled = true;

      addPair('insp.id', mkText(ph.id, val => {
        const clean = val.trim(); if (!clean || clean === ph.id || S.getPhaseById(clean)) { S.state._keepInspScrollOnce = true; S.renderInspector(); return; }
        S.pushUndo(); const oldId = ph.id; ph.id = clean;
        if (sched.phaseGraph.initialPhaseId === oldId) sched.phaseGraph.initialPhaseId = clean;
        for (const ev of (ph.events || [])) { if (ev.phaseId === oldId) ev.phaseId = clean; }
        for (const other of phases) { for (const tr of (other.transitions || [])) { if (tr.targetPhaseId === oldId) tr.targetPhaseId = clean; } }
        if (S.state.jobDoc) {
          for (const b of (S.getBurstArray() || [])) { if (b.phaseId === oldId) { b.phaseId = clean; S.markJobDirty(); } }
          for (const m of (S.state.jobDoc.mitigationPlan || [])) { if (m.phaseId === oldId) { m.phaseId = clean; S.markJobDirty(); } }
        }
        S.state._keepInspScrollOnce = true;
        S.state.activePhaseId = clean; S.state.selected = { lane: 'phase', phaseId: clean, key: `phase:${clean}` };
        S.markEncounterDirty(); S.renderWorkspace();
      }), null, 'insp.name', mkText(ph.name || '', val => { S.pushUndo(); ph.name = val.trim() || undefined; S.markEncounterDirty(); S.renderWorkspace(); }), null);

      const isInit = sched.phaseGraph.initialPhaseId === ph.id;
      const initBtn = document.createElement('button'); initBtn.type = 'button'; initBtn.disabled = isInit;
      initBtn.textContent = isInit ? t('insp.alreadyInitial') : t('insp.initialBtn');
      initBtn.onclick = () => { S.pushUndo(); sched.phaseGraph.initialPhaseId = ph.id; S.markEncounterDirty(); S.renderWorkspace(); };
      fields.appendChild(initBtn);

      const adv = addAdvancedSection();
      addSingle('insp.encLen', mkSecNum(sched.lengthMs || 180000, valMs => { S.pushUndo(); sched.lengthMs = Math.max(10000, Math.round(valMs)); S.markEncounterDirty(); S.renderWorkspace(); }, 10), null, adv);
      addCheck('insp.reentrant', !!ph.reentrant, chk => { S.pushUndo(); if (chk) ph.reentrant = true; else delete ph.reentrant; S.markEncounterDirty(); S.renderWorkspace(); }, 'reentrant', adv);
    } else if (sel.lane === 'script') {
      $('btnDeleteNode').disabled = false; $('btnToggleLock').disabled = true;
      const sc = S.state.scripts[sel.index]; addSingle('insp.scriptPath', mkText(sc ? sc.relativePath : '', () => {}, true));
    } else if (!S.state.jobDoc) {
      S.state.selected = null; S.renderInspector(); return;
    } else {
      $('btnDeleteNode').disabled = false; $('btnToggleLock').disabled = false;

      if (sel.lane === 'burst') {
        const arr = S.getBurstArray(), b = arr && arr[sel.index];
        if (!b) { S.state.selected = null; S.renderInspector(); return; }
        const info = S.getBurstLocalRange(b);

        addPair('insp.burstLocal', mkSecNum(info.localStart, valMs => {
          S.pushUndo(); const pid = b.phaseId || (S.getPhases().length > 0 ? info.phaseId : null);
          b.offsetMs = Math.max(0, Math.round(valMs)); b.startMs = (pid ? (S.state.nominalStarts[pid] ?? 0) : 0) + b.offsetMs;
          b.endMs = b.startMs + info.dur; b.origin = 'manual'; S.sortBurstWindows(); sel.index = arr.indexOf(b); sel.key = `burst:${sel.index}`; S.state._keepInspScrollOnce = true; S.markJobDirty(); S.renderWorkspace();
        }, 0), 'offsetMs',
        'insp.durationMs', mkSecNum(info.dur, valMs => { S.pushUndo(); b.endMs = Number(b.startMs || 0) + Math.max(500, Math.round(valMs)); b.origin = 'manual'; S.markJobDirty(); S.renderWorkspace(); }, 0.5), null);

        addPair('insp.mode', mkEnumSelect('burstMode', ['forbidden', 'allowed'], String(b.mode || 'allowed').toLowerCase(), val => { S.pushUndo(); b.mode = val; b.origin = 'manual'; S.markJobDirty(); S.renderWorkspace(); }), null,
                'insp.phase', mkPhaseSelect(b.phaseId || 'global', val => {
                  S.pushUndo(); b.phaseId = val === 'global' ? null : val;
                  b.startMs = (val === 'global' ? 0 : (S.state.nominalStarts[val] ?? 0)) + info.localStart; b.endMs = b.startMs + info.dur;
                  b.offsetMs = info.localStart; b.origin = 'manual'; S.sortBurstWindows(); sel.index = arr.indexOf(b); sel.key = `burst:${sel.index}`; S.state._keepInspScrollOnce = true; S.markJobDirty(); S.renderWorkspace();
                }), null);
        addCheck('insp.locked', !!b.locked, chk => { S.pushUndo(); b.locked = chk; b.origin = 'manual'; S.markJobDirty(); S.renderWorkspace(); }, 'locked');

        const adv = addAdvancedSection();
        addPair('insp.globalStart', mkSecNum(b.startMs, valMs => {
          S.pushUndo(); const d = Math.max(500, Number(b.endMs) - Number(b.startMs)); b.startMs = Math.max(0, Math.round(valMs)); b.endMs = b.startMs + d;
          b.offsetMs = Math.max(0, b.startMs - (S.state.nominalStarts[b.phaseId || 'global'] ?? 0)); b.origin = 'manual'; S.sortBurstWindows(); sel.index = arr.indexOf(b); sel.key = `burst:${sel.index}`; S.state._keepInspScrollOnce = true; S.markJobDirty(); S.renderWorkspace();
        }, 0), 'globalStart',
        'insp.origin', mkEnumSelect('origin', ['auto', 'manual'], b.origin === 'manual' ? 'manual' : 'auto', val => { S.pushUndo(); b.origin = val; S.markJobDirty(); S.renderWorkspace(); }), 'origin', adv);
      } else if (sel.lane === 'mitigation') {
        const m = (S.state.jobDoc.mitigationPlan || [])[sel.index];
        if (!m) { S.state.selected = null; S.renderInspector(); return; }
        const eventMap = S.buildEventLookup(), spec = S.getMitigationSpec(m, eventMap), profile = S.getActiveProfile();
        addActionInputs(spec.actionKind, spec.target, (nk, nt) => {
          S.pushUndo();
          const prevSpec = profile && Array.isArray(profile.mitigationProfile) ? profile.mitigationProfile.find(x => x.command === spec.target) : null;
          const nextSpec = nk === 'command' && profile && Array.isArray(profile.mitigationProfile) ? profile.mitigationProfile.find(x => x.command === nt) : null;
          if (nextSpec && prevSpec && Number(m.leadMs) === Number(prevSpec.leadMs)) m.leadMs = Number(nextSpec.leadMs);
          S.applyActionToMitigation(m, nk, nt); m.origin = 'manual'; S.markJobDirty(); S.renderWorkspace();
        }, addSingle);
        addPair('insp.mitTrigLocal', mkSecNum(spec.localTriggerMs, valMs => { S.pushUndo(); m.offsetMs = Math.max(0, Math.round(valMs)) + spec.leadMs; m.origin = 'manual'; S.markJobDirty(); S.renderWorkspace(); }, 0), 'offsetMs',
                'insp.leadMs', mkSecNum(spec.leadMs, valMs => { S.pushUndo(); m.leadMs = Math.max(0, Math.round(valMs)); m.origin = 'manual'; S.markJobDirty(); S.renderWorkspace(); }, 0), 'leadMs');
        const evOpts = Object.values(eventMap).map(item => [item.ev.id, `[${item.phaseId}] ${item.ev.name || item.ev.id} (${fmtMs(item.offsetMs)})`]);
        if (evOpts.length > 0) {
          addSingle('insp.linkedEvent', mkSelect(evOpts, m.eventId || evOpts[0][0], val => {
            S.pushUndo(); m.eventId = val; const ti = eventMap[val];
            if (ti) { m.phaseId = ti.phaseId === 'global' ? undefined : ti.phaseId; m.offsetMs = ti.offsetMs; }
            m.origin = 'manual'; S.markJobDirty(); S.renderWorkspace();
          }), 'linkedEvent');
        }
        addCheck('insp.locked', !!m.locked, chk => { S.pushUndo(); m.locked = chk; m.origin = 'manual'; S.markJobDirty(); S.renderWorkspace(); }, 'locked');

        const adv = addAdvancedSection();
        addPair('insp.id', mkText(m.id || '', val => { S.pushUndo(); m.id = val.trim() || undefined; m.origin = 'manual'; S.markJobDirty(); S.renderWorkspace(); }), null,
                'insp.phase', mkPhaseSelect(spec.phaseId, val => { S.pushUndo(); m.phaseId = val === 'global' ? null : val; m.origin = 'manual'; S.markJobDirty(); S.renderWorkspace(); }), null, adv);
        addSingle('insp.origin', mkEnumSelect('origin', ['auto', 'manual'], m.origin === 'manual' ? 'manual' : 'auto', val => { S.pushUndo(); m.origin = val; S.markJobDirty(); S.renderWorkspace(); }), 'origin', adv);
      } else if (sel.lane === 'rule') {
        const rule = (S.state.jobDoc.rules || [])[sel.index];
        if (!rule) { S.state.selected = null; S.renderInspector(); return; }
        const rInfo = S.getRulePhaseAndLocalMs(rule), act = S.getRuleActionSpec(rule);
        addActionInputs(act.actionKind, act.target, (nk, nt) => { S.pushUndo(); S.applyActionToRule(rule, nk, nt); rule.origin = 'manual'; S.markJobDirty(); S.renderWorkspace(); }, addSingle);
        addPair('insp.mitTrigLocal', mkSecNum(rInfo.usesCombatElapsed ? rInfo.globalMs : rInfo.localMs, valMs => {
          S.pushUndo(); const localMs = Math.max(0, Math.round(valMs));
          S.setRuleLocalMs(rule, localMs, (S.state.nominalStarts[rInfo.phaseId] ?? 0) + localMs); rule.origin = 'manual'; S.markJobDirty(); S.renderWorkspace();
        }, 0), 'offsetMs',
        'insp.repeat', mkEnumSelect('repeat', ['once', 'everyFrame', 'cooldown'], rule.repeat || 'once', val => { S.pushUndo(); rule.repeat = val; rule.origin = 'manual'; S.markJobDirty(); S.renderWorkspace(); }), 'repeat');
        addSingle('insp.phase', mkPhaseSelect(rInfo.phaseId, val => {
          S.pushUndo(); const curMs = rInfo.usesCombatElapsed ? rInfo.globalMs : rInfo.localMs;
          rule.when = val !== 'global'
            ? { kind: 'all', operands: [{ kind: 'phase', fact: 'PhaseId', op: 'Equal', value: val }, { kind: 'phase', fact: 'PhaseElapsedMs', op: 'GreaterOrEqual', value: curMs }] }
            : { kind: 'encounter', fact: 'CombatElapsedMs', op: 'GreaterOrEqual', value: curMs };
          rule.origin = 'manual'; S.markJobDirty(); S.renderWorkspace();
        }));
        addCheck('insp.locked', !!rule.locked, chk => { S.pushUndo(); rule.locked = chk; rule.origin = 'manual'; S.markJobDirty(); S.renderWorkspace(); }, 'locked');
        const adv = addAdvancedSection();
        addPair('insp.id', mkText(rule.id || '', val => { S.pushUndo(); rule.id = val.trim() || undefined; rule.origin = 'manual'; S.markJobDirty(); S.renderWorkspace(); }), null,
                'insp.origin', mkEnumSelect('origin', ['auto', 'manual'], rule.origin === 'manual' ? 'manual' : 'auto', val => { S.pushUndo(); rule.origin = val; S.markJobDirty(); S.renderWorkspace(); }), 'origin', adv);
      }
    }

    S.state.lastInspSelKey = sel.key;
    S.state._keepInspScrollOnce = false;
    if (inspEl) inspEl.scrollTop = sameNode ? prevScroll : 0;
  };

  function addActionInputs(curKind, curTarget, onApply, addSingle) {
    const manifest = S.getActiveCapabilityManifest(), profile = S.getActiveProfile();
    const kindSel = document.createElement('select');
    ['command', 'mutation', 'hotkey', 'script'].forEach(v => {
      const o = document.createElement('option'); o.value = v; o.textContent = S.enumLabel('actionKind', v); kindSel.appendChild(o);
    });
    kindSel.value = curKind;
    addSingle('insp.actionKind', kindSel, 'actionKind');

    const wrap = document.createElement('div');
    const skillSel = document.createElement('select');
    const customWrap = document.createElement('div'); customWrap.className = 'action-custom-wrap';
    const customInp = document.createElement('input'); customInp.type = 'text'; customInp.placeholder = S.t('action.customPh');
    customWrap.appendChild(customInp);
    wrap.appendChild(skillSel);
    wrap.appendChild(customWrap);

    function populateSkillSelect(kindVal, targetVal) {
      skillSel.innerHTML = '';
      const built = S.buildActionOptionGroups(kindVal, manifest, profile, targetVal);
      let firstVal = '';
      for (const grp of built.groups) {
        const og = document.createElement('optgroup');
        og.label = grp.label;
        for (const opt of grp.options) {
          if (!firstVal) firstVal = opt.value;
          const o = document.createElement('option');
          o.value = opt.value;
          o.textContent = opt.label;
          og.appendChild(o);
        }
        skillSel.appendChild(og);
      }
      const customOpt = document.createElement('option');
      customOpt.value = '__custom__';
      customOpt.textContent = S.t('action.customOpt');
      skillSel.appendChild(customOpt);

      if (targetVal && built.isKnownCurrent) {
        skillSel.value = targetVal;
        customWrap.style.display = 'none';
      } else if (!targetVal && firstVal) {
        skillSel.value = firstVal;
        customWrap.style.display = 'none';
      } else {
        skillSel.value = '__custom__';
        customInp.value = targetVal || '';
        customWrap.style.display = 'block';
      }
      return firstVal;
    }

    populateSkillSelect(curKind, curTarget);

    kindSel.onchange = () => {
      const firstVal = populateSkillSelect(kindSel.value, '');
      if (firstVal) onApply(kindSel.value, firstVal);
      else customInp.focus();
    };
    skillSel.onchange = () => {
      if (skillSel.value === '__custom__') {
        customWrap.style.display = 'block';
        customInp.focus();
      } else {
        customWrap.style.display = 'none';
        onApply(kindSel.value, skillSel.value);
      }
    };
    customInp.onchange = () => {
      const val = customInp.value.trim();
      if (val) onApply(kindSel.value, val);
    };

    addSingle('insp.targetKey', wrap, 'targetKey');
  }

  S.addNewPhase = function () {
    if (!S.state.encounterDoc) return;
    S.pushUndo();
    if (!S.state.encounterDoc.schedule) S.state.encounterDoc.schedule = { lengthMs: 180000 };
    if (!S.state.encounterDoc.schedule.phaseGraph) {
      S.state.encounterDoc.schedule.phaseGraph = { initialPhaseId: 'P1', phases: [{ id: 'P1', name: 'P1', events: S.state.encounterDoc.schedule.events || [], transitions: [] }] };
      delete S.state.encounterDoc.schedule.events;
    }
    const phases = S.state.encounterDoc.schedule.phaseGraph.phases;
    let idx = phases.length + 1; while (phases.some(p => p.id === `P${idx}`)) idx++;
    const newId = `P${idx}`;
    phases.push({ id: newId, name: newId, events: [], transitions: [] });
    S.state.activePhaseId = newId; S.state.viewMode = 'phase'; S.state.selectedPathIndex = -1;
    S.state.selected = { lane: 'phase', phaseId: newId, key: `phase:${newId}` };
    S.markEncounterDirty(); S.renderWorkspace(); S.showToast(S.t('toast.added'), 'ok');
  };

  S.addNodeByKind = function (kind, explicitLocalMs, explicitPhaseId) {
    const pid = explicitPhaseId || S.state.activePhaseId, activePh = S.getPhaseById(pid), sched = S.getSchedule();
    if (kind === 'transition') {
      if (!activePh) return; S.pushUndo(); if (!Array.isArray(activePh.transitions)) activePh.transitions = [];
      const other = S.getPhases().find(p => p.id !== activePh.id) || activePh;
      activePh.transitions.push({ targetPhaseId: other.id, priority: 10, trigger: { kind: 'time', atMs: explicitLocalMs ?? (S.state.nominalDurations[activePh.id] || 60000) } });
      const idx = activePh.transitions.length - 1;
      S.state.selected = { lane: 'transition', phaseId: activePh.id, index: idx, key: `transition:${activePh.id}:${idx}` };
      S.markEncounterDirty(); S.renderWorkspace(); S.showToast(S.t('toast.added'), 'ok'); return;
    }
    if (kind === 'event') {
      if (!S.state.encounterDoc) return; S.pushUndo();
      const targetArr = activePh ? (activePh.events || (activePh.events = [])) : (sched.events || (sched.events = []));
      const newOff = explicitLocalMs ?? (targetArr.length > 0 ? Number(targetArr[targetArr.length - 1].offsetMs || 0) + 10000 : 10000);
      const prefix = (activePh ? activePh.id : 'ev').toLowerCase().replace(/[^a-z0-9]/g, ''), eventMap = S.buildEventLookup();
      let n = targetArr.length + 1; while (eventMap[`${prefix}-ev-${n}`]) n++;
      const newEv = { id: `${prefix}-ev-${n}`, offsetMs: newOff, actionId: 10000, name: 'New Mechanic', castMs: 4000, kind: 'Raidwide', damageType: 'Magical', severity: 'High' };
      if (activePh) newEv.phaseId = activePh.id;
      targetArr.push(newEv);
      if (activePh) S.sortPhaseEventsAndSyncMitigations(activePh); else targetArr.sort((a, b) => a.offsetMs - b.offsetMs);
      S.state.selected = { lane: 'event', phaseId: pid, eventId: newEv.id, key: `event:${newEv.id}` };
      S.markEncounterDirty(); S.renderWorkspace(); S.showToast(S.t('toast.added'), 'ok'); return;
    }
    if (kind === 'window') {
      if (!S.state.encounterDoc) return; S.pushUndo();
      if (activePh) {
        if (!Array.isArray(activePh.windows)) activePh.windows = [];
        const newOff = explicitLocalMs ?? (activePh.windows.length > 0 ? Number(activePh.windows[activePh.windows.length - 1].offsetMs || 0) + Number(activePh.windows[activePh.windows.length - 1].durationMs || 0) + 5000 : 10000);
        const w = { offsetMs: newOff, durationMs: 8000, window: 'untargetable' };
        activePh.windows.push(w); S.sortPhaseWindows(activePh);
        const idx = activePh.windows.indexOf(w);
        S.state.selected = { lane: 'window', phaseId: activePh.id, index: idx, key: `window:${activePh.id}:${idx}` };
      } else {
        if (!Array.isArray(sched.segments)) sched.segments = [];
        const newStart = explicitLocalMs ?? (sched.segments.length > 0 ? Number(sched.segments[sched.segments.length - 1].endMs || 0) + 5000 : 10000);
        const seg = { startMs: newStart, endMs: newStart + 8000, window: 'untargetable' };
        sched.segments.push(seg); const idx = sched.segments.indexOf(seg);
        S.state.selected = { lane: 'window', phaseId: 'global', index: idx, key: `window:global:${idx}` };
      }
      S.markEncounterDirty(); S.renderWorkspace(); S.showToast(S.t('toast.added'), 'ok'); return;
    }
    if (!S.state.jobDoc) return;
    const manifest = S.getActiveCapabilityManifest(), profile = S.getActiveProfile();
    if (kind === 'mitigation') {
      S.pushUndo(); if (!Array.isArray(S.state.jobDoc.mitigationPlan)) S.state.jobDoc.mitigationPlan = [];
      const eventMap = S.buildEventLookup(), chosenEv = Object.values(eventMap).filter(e => e.phaseId === pid)[0] || Object.values(eventMap)[0];
      const rec = S.pickRecommendedMitigation(chosenEv ? chosenEv.ev.kind : 'Raidwide', profile, manifest);
      const leadMs = rec.leadMs, newIdx = S.state.jobDoc.mitigationPlan.length;
      S.state.jobDoc.mitigationPlan.push({ id: `manual-mit-${newIdx + 1}`, eventId: chosenEv ? chosenEv.ev.id : 'event-1', phaseId: pid === 'global' ? undefined : pid, offsetMs: explicitLocalMs !== undefined ? explicitLocalMs + leadMs : (chosenEv ? chosenEv.offsetMs : 10000), leadMs, command: rec.command, origin: 'manual', locked: false });
      S.state.selected = { lane: 'mitigation', index: newIdx, key: `mitigation:${newIdx}` };
      S.markJobDirty(); S.renderWorkspace(); S.showToast(S.t('toast.added'), 'ok'); return;
    }
    if (kind === 'burst') {
      S.pushUndo(); if (!S.state.jobDoc.burstPlan) S.state.jobDoc.burstPlan = { windows: [] };
      const arr = S.getBurstArray() || (S.state.jobDoc.burstPlan.windows = []), normPid = pid === 'global' ? null : pid, nomStart = normPid ? (S.state.nominalStarts[normPid] ?? 0) : 0, localOff = explicitLocalMs ?? 5000;
      const nw = { startMs: nomStart + localOff, endMs: nomStart + localOff + 15000, mode: 'allowed', phaseId: normPid, offsetMs: localOff, action: 'burst', origin: 'manual', locked: false };
      arr.push(nw); S.sortBurstWindows(); const idx = arr.indexOf(nw);
      S.state.selected = { lane: 'burst', index: idx, key: `burst:${idx}` };
      S.markJobDirty(); S.renderWorkspace(); S.showToast(S.t('toast.added'), 'ok'); return;
    }
    if (kind === 'rule') {
      S.pushUndo(); if (!Array.isArray(S.state.jobDoc.rules)) S.state.jobDoc.rules = [];
      const newIdx = S.state.jobDoc.rules.length, off = explicitLocalMs ?? 5000;
      const defaultMut = (manifest && manifest.mutationKeys && manifest.mutationKeys[0]) || 'burst.off';
      S.state.jobDoc.rules.push({
        id: `manual-rule-${newIdx + 1}`,
        when: pid !== 'global' ? { kind: 'all', operands: [{ kind: 'phase', fact: 'PhaseId', op: 'Equal', value: pid }, { kind: 'phase', fact: 'PhaseElapsedMs', op: 'GreaterOrEqual', value: off }] } : { kind: 'encounter', fact: 'CombatElapsedMs', op: 'GreaterOrEqual', value: off },
        then: [{ kind: 'setting', mutationKey: defaultMut }], repeat: 'once', origin: 'manual', locked: false
      });
      S.state.selected = { lane: 'rule', index: newIdx, key: `rule:${newIdx}` };
      S.markJobDirty(); S.renderWorkspace(); S.showToast(S.t('toast.added'), 'ok');
    }
  };

  S.deleteSelectedNode = function () {
    const sel = S.state.selected; if (!sel) return;
    S.pushUndo();
    let scriptRemoved = false;
    if (sel.lane === 'event') {
      const info = S.buildEventLookup()[sel.eventId], sched = S.getSchedule();
      if (info && info.phaseRef && Array.isArray(info.phaseRef.events)) { const i = info.phaseRef.events.indexOf(info.ev); if (i >= 0) info.phaseRef.events.splice(i, 1); }
      else if (info && sched && Array.isArray(sched.events)) { const i = sched.events.indexOf(info.ev); if (i >= 0) sched.events.splice(i, 1); }
      S.markEncounterDirty();
    } else if (sel.lane === 'window') {
      const sched = S.getSchedule(), ph = sel.phaseId !== 'global' ? S.getPhaseById(sel.phaseId) : null;
      if (ph && Array.isArray(ph.windows)) ph.windows.splice(sel.index, 1); else if (sched && Array.isArray(sched.segments)) sched.segments.splice(sel.index, 1);
      S.markEncounterDirty();
    } else if (sel.lane === 'transition') {
      const ph = S.getPhaseById(sel.phaseId); if (ph && Array.isArray(ph.transitions)) ph.transitions.splice(sel.index, 1); S.markEncounterDirty();
    } else if (sel.lane === 'phase') {
      const sched = S.getSchedule(), phases = S.getPhases();
      if (phases.length > 1) {
        const idx = phases.findIndex(p => p.id === sel.phaseId);
        if (idx >= 0) {
          phases.splice(idx, 1);
          for (const p of phases) p.transitions = (p.transitions || []).filter(tr => tr.targetPhaseId !== sel.phaseId);
          if (sched.phaseGraph.initialPhaseId === sel.phaseId) sched.phaseGraph.initialPhaseId = phases[0].id;
          S.state.activePhaseId = sched.phaseGraph.initialPhaseId; S.markEncounterDirty();
        }
      }
    } else if (sel.lane === 'burst' && S.state.jobDoc) { const arr = S.getBurstArray(); if (arr) arr.splice(sel.index, 1); S.markJobDirty(); }
    else if (sel.lane === 'mitigation' && S.state.jobDoc) { S.state.jobDoc.mitigationPlan.splice(sel.index, 1); S.markJobDirty(); }
    else if (sel.lane === 'rule' && S.state.jobDoc) { S.state.jobDoc.rules.splice(sel.index, 1); S.markJobDirty(); }
    else if (sel.lane === 'script') { const sc = S.state.scripts[sel.index]; if (sc) S.removeScriptByPath(sc.relativePath); scriptRemoved = true; S.markJobDirty(); }
    S.state.selected = null; S.renderWorkspace(); if (scriptRemoved) S.renderScriptsTab(); S.showToast(S.t('toast.deleted'), 'ok');
  };

  S.toggleLockSelected = function () {
    const sel = S.state.selected; if (!sel || !S.state.jobDoc) return;
    let obj = null;
    if (sel.lane === 'burst') obj = (S.getBurstArray() || [])[sel.index];
    else if (sel.lane === 'mitigation') obj = (S.state.jobDoc.mitigationPlan || [])[sel.index];
    else if (sel.lane === 'rule') obj = (S.state.jobDoc.rules || [])[sel.index];
    if (!obj) return;
    S.pushUndo(); obj.locked = !obj.locked; obj.origin = 'manual'; S.markJobDirty(); S.renderWorkspace();
  };

  S.nudgeSelectedMs = function (deltaMs) {
    const sel = S.state.selected; if (!sel) return;
    if (sel.lane === 'event') {
      const info = S.buildEventLookup()[sel.eventId]; if (!info) return;
      S.pushUndo(); const oldOff = Number(info.ev.offsetMs || 0); info.ev.offsetMs = Math.max(0, oldOff + deltaMs);
      if (info.phaseRef) S.sortPhaseEventsAndSyncMitigations(info.phaseRef, info.ev, oldOff);
      else if (S.getSchedule()?.events) S.getSchedule().events.sort((a, b) => a.offsetMs - b.offsetMs);
      S.markEncounterDirty();
    } else if (sel.lane === 'window') {
      const ph = sel.phaseId !== 'global' ? S.getPhaseById(sel.phaseId) : null, sched = S.getSchedule(), w = ph ? (ph.windows || [])[sel.index] : ((sched && sched.segments) || [])[sel.index];
      if (!w) return; S.pushUndo();
      if (ph) { w.offsetMs = Math.max(0, Number(w.offsetMs || 0) + deltaMs); S.sortPhaseWindows(ph); sel.index = ph.windows.indexOf(w); sel.key = `window:${ph.id}:${sel.index}`; }
      else { const d = Number(w.endMs) - Number(w.startMs); w.startMs = Math.max(0, Number(w.startMs) + deltaMs); w.endMs = w.startMs + d; sched.segments.sort((a, b) => a.startMs - b.startMs); sel.index = sched.segments.indexOf(w); sel.key = `window:global:${sel.index}`; }
      S.markEncounterDirty();
    } else if (sel.lane === 'burst' && S.state.jobDoc) {
      const arr = S.getBurstArray(), b = arr && arr[sel.index]; if (!b) return; S.pushUndo();
      const info = S.getBurstLocalRange(b); b.offsetMs = Math.max(0, info.localStart + deltaMs);
      b.startMs = (b.phaseId ? (S.state.nominalStarts[b.phaseId] ?? 0) : 0) + b.offsetMs; b.endMs = b.startMs + info.dur;
      b.origin = 'manual'; S.sortBurstWindows(); sel.index = arr.indexOf(b); sel.key = `burst:${sel.index}`; S.markJobDirty();
    } else if (sel.lane === 'mitigation' && S.state.jobDoc) {
      const m = (S.state.jobDoc.mitigationPlan || [])[sel.index]; if (!m) return; S.pushUndo();
      const spec = S.getMitigationSpec(m, S.buildEventLookup()); m.offsetMs = Math.max(0, spec.localTriggerMs + deltaMs) + spec.leadMs; m.origin = 'manual'; S.markJobDirty();
    } else if (sel.lane === 'rule' && S.state.jobDoc) {
      const rule = (S.state.jobDoc.rules || [])[sel.index]; if (!rule) return; S.pushUndo();
      const rInfo = S.getRulePhaseAndLocalMs(rule), nextLocal = Math.max(0, (rInfo.usesCombatElapsed ? rInfo.globalMs : rInfo.localMs) + deltaMs);
      S.setRuleLocalMs(rule, nextLocal, (S.state.nominalStarts[rInfo.phaseId] ?? 0) + nextLocal); rule.origin = 'manual'; S.markJobDirty();
    } else return;
    S.renderWorkspace();
  };
})();
