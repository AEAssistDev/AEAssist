"""从独立的 M10S 回放清单提取最小测试输入，不读取待测副本轴或职业轴。"""
import argparse
import json
from pathlib import Path


def extract(cache, key):
    fight = json.loads((cache / (key + '.json')).read_text(encoding='utf-8-sig'))
    if (not fight['kill'] or fight['encounterId'] != 102 or
            f"{fight['reportCode']}_{fight['fightId']}" != key):
        raise ValueError(f'Expected an M10S kill: {key}')
    actors = {a['id']: a for a in fight['actors']}
    edges, phases, actions = [], {}, {}
    for event in sorted(fight['events'], key=lambda e: e['timestamp']):
        t = event['timestamp'] - fight['startTime']
        if not 0 <= t <= fight['endTime'] - fight['startTime']:
            continue
        source = actors.get(event.get('sourceID'), {})
        target = actors.get(event.get('targetID'), {})
        action = event.get('abilityGameID') or (event.get('ability') or {}).get('guid')
        if event['type'] == 'begincast' and source.get('type') in ('NPC', 'Boss') and action in (46539, 47256, 46533):
            phases.setdefault(action, t)
        if event['type'] == 'targetabilityupdate' and target.get('gameID') == 19292:
            edges.append((t, event['targetable'], event['targetID'], event.get('targetInstance') or 1))
        if event['type'] == 'cast' and source.get('type') == 'Player' and action in (17209, 116):
            # 一个动作只采用同一个玩家的序列，绝不把多个玩家合为一人。
            actions.setdefault(action, {}).setdefault(source['id'], []).append(t)
    p2, p3, p4 = (phases[i] for i in (46539, 47256, 46533))
    if (len(edges) != 2 or [e[1] for e in edges] != [1, 0] or edges[0][2:] != edges[1][2:]
            or not 0 < p2 < p3 < edges[0][0] < p4 < edges[1][0]):
        raise ValueError(f'Unexpected phase or prison edges: {key}')
    def casts(action):
        actors_for_action = actions.get(action, {})
        if len(actors_for_action) > 1:
            raise ValueError(f'Ambiguous player: {key} / {action}')
        return [t for t in next(iter(actors_for_action.values()), []) if p3 <= t < p4]
    return dict(p2=p2, p3=p3, p4=p4, prisonOn=edges[0][0], prisonOff=edges[1][0],
                hypercharge=casts(17209), paeon=casts(116))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--cache-dir', required=True, type=Path)
    parser.add_argument('--out', required=True, type=Path)
    args = parser.parse_args()
    oracle = json.loads(Path(__file__).with_name('specs').joinpath('savage/m10s.replay.json').read_text(encoding='utf-8-sig'))
    samples = oracle['fights'] + oracle['holdout']
    if len(samples) != len(set(samples)):
        raise ValueError('Duplicate samples')
    rows = [json.dumps(extract(args.cache_dir, key)) for key in samples]
    args.out.write_text('[\n  ' + ',\n  '.join(rows) + '\n]\n', encoding='utf-8')
