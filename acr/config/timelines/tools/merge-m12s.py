import json, sys

sys.path.insert(0, 'artifacts/timeline-gen')
import finalize as F


def load_json(p):
    with open(p, encoding='utf-8') as f:
        return json.load(f)


def main():
    fights = {f['slug']: f for f in load_json('artifacts/timeline-gen/fights.json')['fights']}
    meta = dict(fights['m12s'])
    acts = load_json('artifacts/timeline-gen/lumina.json').get('actions', {})
    F.acts_global.update(acts)

    p1 = F.finalize(load_json('artifacts/timeline-gen/drafts/m12s.encounter.json'), meta, acts)
    p2 = F.finalize(load_json('artifacts/timeline-gen/drafts/m12s-p2.encounter.json'), meta, acts)

    off = p1['schedule']['lengthMs']
    p1_phase = p1['schedule']['phaseGraph']['phases'][0]
    p2_phase = p2['schedule']['phaseGraph']['phases'][0]
    for ev in p2_phase.get('events', []):
        ev['offsetMs'] = (ev.get('offsetMs') or 0) + off
        ev['impactOffsetMs'] = (ev.get('impactOffsetMs') or 0) + off
        old = ev.get('id', '')
        ev['id'] = old.replace('p1_', 'p2_', 1) if old.startswith('p1_') else 'p2_' + old
        p1_phase['events'].append(ev)
    for sp in p2_phase.get('syncPoints', []) or []:
        sp['expectedOffsetMs'] = (sp.get('expectedOffsetMs') or 0) + off
        p1_phase.setdefault('syncPoints', []).append(sp)

    p1_phase['events'].sort(key=lambda e: (e.get('offsetMs') or 0, e.get('actionId') or 0))
    p1['schedule']['lengthMs'] = off + p2['schedule']['lengthMs']
    p1['id'] = 'm12s'
    p1['title'] = meta['title']
    p1['evidence'].append({
        'kind': 'phase-merge',
        'claim': f"Merged FFLogs phase-2 fight (encounter 105) after phase-1 clear; phase-2 events offset by {off}ms (phase-1 length).",
        'metrics': {'phase1LengthMs': off, 'phase2LengthMs': p2['schedule']['lengthMs'], 'mergedEvents': len(p1_phase['events'])},
    })
    p1['unresolved'] = [u for u in p1.get('unresolved', []) + p2.get('unresolved', [])
                        if u.get('kind') == 'downtime-source']
    out = 'artifacts/timeline-gen/final/m12s.encounter.json'
    with open(out, 'w', encoding='utf-8') as f:
        json.dump(p1, f, ensure_ascii=False, indent=2)
    print(f'MERGED {out} events={len(p1_phase["events"])} length={p1["schedule"]["lengthMs"]}')


if __name__ == '__main__':
    main()
