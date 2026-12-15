import json, os, sys

def load(p):
    with open(p, 'r', encoding='utf-8') as f:
        return json.load(f)

SEV = {'Lethal': 4, 'High': 3, 'Medium': 2, 'Low': 1}


def clean_event_list(events, acts):
    seen = {}
    for ev in events:
        aid = ev.get('actionId') or 0
        if aid == 48039:  # 全职业普攻，减伤轴噪声
            continue
        key = (aid, (ev.get('offsetMs') or 0) // 250)
        cur = seen.get(key)
        if cur is None:
            seen[key] = dict(ev)
            continue
        if SEV.get(ev.get('severity'), 2) > SEV.get(cur.get('severity'), 2) or (
            SEV.get(ev.get('severity'), 2) == SEV.get(cur.get('severity'), 2)
            and (ev.get('castMs') or 0) > (cur.get('castMs') or 0)
        ):
            merged = dict(ev)
            merged['id'] = cur['id']
            seen[key] = merged

    cleaned = sorted(seen.values(), key=lambda e: (e.get('offsetMs') or 0, e.get('actionId') or 0))
    for ev in cleaned:
        info = acts.get(str(ev.get('actionId') or 0))
        if not info:
            continue
        if info.get('name'):
            ev['name'] = info['name']
        if not ev.get('castMs') and (info.get('castMs') or 0) > 0:
            ev['castMs'] = info['castMs']
            ev['impactOffsetMs'] = min(ev.get('impactOffsetMs') or 0, ev['castMs'])

    # 第二遍：同名技能 1s 窗口合并（Boss 多 id 变体/多段同名伤害），保留最早时间、最大读条与最高威胁
    by_name = {}
    for ev in cleaned:
        key = (ev.get('name') or str(ev.get('actionId')), (ev.get('offsetMs') or 0) // 1000)
        cur = by_name.get(key)
        if cur is None:
            by_name[key] = ev
            continue
        if SEV.get(ev.get('severity'), 2) > SEV.get(cur.get('severity'), 2):
            merged = dict(ev)
            merged['id'] = cur['id']
            merged['offsetMs'] = cur.get('offsetMs')
            merged['impactOffsetMs'] = min(ev.get('impactOffsetMs') or 0, cur.get('impactOffsetMs') or 0)
            merged['castMs'] = max(ev.get('castMs') or 0, cur.get('castMs') or 0)
            by_name[key] = merged
        else:
            cur['castMs'] = max(cur.get('castMs') or 0, ev.get('castMs') or 0)
    return sorted(by_name.values(), key=lambda e: (e.get('offsetMs') or 0, e.get('actionId') or 0))


def finalize(doc, meta, acts):
    doc['id'] = meta['slug']
    doc['title'] = meta['title']
    doc['territoryId'] = meta['territory']
    doc['contentId'] = meta['contentId']
    doc['zone'] = meta['zone']
    doc['patch'] = meta['patch']

    sched = doc['schedule']
    kept_total = 0
    phases = sched.get('phaseGraph', {}).get('phases', [])
    for ph in phases:
        ph_cleaned = clean_event_list(ph.get('events') or [], acts)
        ph['events'] = ph_cleaned
        kept_total += len(ph_cleaned)

    if sched.get('events'):
        top_cleaned = clean_event_list(sched.get('events') or [], acts)
        sched['events'] = top_cleaned
        kept_total += len(top_cleaned)

    # 保留可解释的未决项，去掉纯占位条目
    doc['unresolved'] = [u for u in doc.get('unresolved', []) if u.get('kind') in ('downtime-source',)]
    doc.setdefault('evidence', []).append({
        'kind': 'post-processing',
        'claim': 'Dropped universal auto-attacks (actionId 48039), de-duplicated co-timed casts within 250ms, renamed abilities and filled cast times from CN game data.',
        'metrics': {'keptEvents': kept_total},
    })
    return doc


def merge(docs, metas):
    base = finalize(docs[0], metas[0], acts_global)
    base['id'] = metas[0]['mergeSlug']
    base['title'] = metas[0]['mergeTitle']
    off = 0
    for doc, meta in zip(docs[1:], metas[1:]):
        off = base['schedule']['lengthMs']
        part = finalize(doc, meta, acts_global)
        for ev in part['schedule']['phaseGraph']['phases'][0]['events']:
            ev['offsetMs'] = (ev.get('offsetMs') or 0) + off
            ev['id'] = ev['id'].replace(meta['zone'], metas[0]['zone']) if meta['zone'] != metas[0]['zone'] else ev['id']
            base['schedule']['phaseGraph']['phases'][0]['events'].append(ev)
        base['schedule']['lengthMs'] = off + part['schedule']['lengthMs']
    base['schedule']['phaseGraph']['phases'][0]['events'].sort(key=lambda e: (e.get('offsetMs') or 0, e.get('actionId') or 0))
    return base


acts_global = {}

if __name__ == '__main__':
    out_path = sys.argv[1]
    fights_path = sys.argv[2]
    lumina_path = sys.argv[3]
    slug = sys.argv[4]
    drafts = sys.argv[5:]
    fights = {f['slug']: f for f in load(fights_path)['fights']}
    acts_global.update(load(lumina_path).get('actions', {}))
    metas = [dict(fights[s]) for s in slug.split('+')]
    docs = [load(p) for p in drafts]
    if len(docs) == 1:
        doc = finalize(docs[0], metas[0], acts_global)
    else:
        metas[0] = dict(metas[0], mergeSlug=metas[0]['slug'], mergeTitle=metas[0]['title'])
        doc = merge(docs, metas)
    doc['id'] = metas[0]['slug'] if len(docs) == 1 else metas[0]['slug'].split('+')[0]
    doc['title'] = metas[0]['title']
    os.makedirs(os.path.dirname(out_path) or '.', exist_ok=True)
    with open(out_path, 'w', encoding='utf-8') as f:
        json.dump(doc, f, ensure_ascii=False, indent=2)
    ev = len(doc['schedule']['phaseGraph']['phases'][0]['events'])
    print(f'FINAL {out_path} events={ev} length={doc["schedule"]["lengthMs"]}')
