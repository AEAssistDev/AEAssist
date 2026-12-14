#!/usr/bin/env python3
"""把同一副本的多段 encounter 时间轴按时间顺序拼成一份（FFLogs 会把一场战斗拆成多个 encounter）。

用于 m12s：FFLogs 把「重量级4」拆成 104 Lindwurm 与 105 Lindwurm II，两段各自的 report
不重叠，旧流程用 merge-m12s.py 手工拼接。本脚本是它的通用版：

  python acr/config/timelines/tools/merge-encounter-parts.py \
      --part artifacts/timeline-gen/composed/m12s.encounter.json \
      --part artifacts/timeline-gen/composed/m12s-p2.encounter.json \
      --link-action 46376 --restart-action 46376 --recovery-action 46296 --recovery-offset-ms 14569 \
      --out artifacts/timeline-gen/composed/m12s.merged.encounter.json

规则（纯机械，不做任何分析）：
- 阶段按 part 顺序排列，第二段的 p1 → 第一段阶段数 + 1，事件 id 前缀同步改名；
- **事件 / 同步点偏移原样保留**：运行时进入阶段时把阶段时钟归零，阶段内偏移一律是「相对本阶段起点」，
  所以第二段事件不能平移到第一段的长度上；每段的首阶段锚点由 compose-encounter 的 `start` 决定
  （m12s 后半把锚点放在 105 的第一个 Boss 读条 46376，即 105 的开场 10.9s，之前没有伤害机制）；
- `--link-action`：把第一段末阶段接到第二段首阶段，触发条件是该技能的第一次读条（连续打通的衔接点）；
- `--restart-action`（可选）：同一条边也从**初始阶段**接一份，用于「后半灭团重来」——副本检查点让人从
  105 重新开始，阶段图会复位回初始阶段，必须能立刻从这里跳进后半阶段；
- schedule.segments 是整场的绝对时间窗，第二段整体平移第一段 lengthMs；
- lengthMs 相加，evidence 记录一条 phase-merge，unresolved 拼接。
"""

import argparse
import json
import re


def load(path):
    with open(path, encoding='utf-8') as f:
        return json.load(f)


def save(path, doc):
    with open(path, 'w', encoding='utf-8') as f:
        json.dump(doc, f, ensure_ascii=False, indent=2)


def rename_ids(node, mapping):
    if isinstance(node, dict):
        for key, value in list(node.items()):
            if key == 'targetPhaseId' and value in mapping:
                node[key] = mapping[value]
            elif key == 'id' and isinstance(value, str) and re.match(r'^p\d+_', value):
                old = value.split('_', 1)[0]
                if old in mapping:
                    node[key] = mapping[old] + '_' + value.split('_', 1)[1]
            else:
                rename_ids(value, mapping)
    elif isinstance(node, list):
        for item in node:
            rename_ids(item, mapping)


def trigger(action_id, bnpc):
    edge = {'kind': 'ability-cast', 'actionId': action_id}
    if bnpc is not None:
        edge['bnpcNameId'] = bnpc
    return edge


def rename_provenance(part, mapping):
    """重命名报告中的阶段引用，但保留原始日志段 ID 和该段内的时间坐标。"""
    def remap(text):
        return re.sub(r'\bp\d+\b', lambda m: mapping.get(m[0], m[0]), text)

    for issue in part.get('unresolved') or []:
        for key in ('id', 'detail'):
            if key in issue:
                issue[key] = remap(issue[key])
    for entry in part.get('evidence') or []:
        entry['claim'] = remap(entry['claim'])
        if entry.get('metrics'):
            entry['metrics'] = {remap(k): v for k, v in entry['metrics'].items()}


def append_transition(phase, target_id, edge, priority=None, elapsed=0):
    """同一条转移边只加一次（重复跑同一份规格不会叠加）。

    priority 省略时取「已有转移条数」，即声明顺序；检查点重来的边要显式传负数，
    因为职业轴生成器 `ProjectTypicalPath` 用 `OrderByDescending(priority)` 挑典型路径，
    让重来边排在衔接边之后，典型路径才是「打完前半接着打后半」，不会跳过中间阶段。
    """
    existing = phase.get('transitions') or []
    for item in existing:
        if (item.get('targetPhaseId') == target_id
                and item.get('trigger') == edge):
            return False
    existing.append({
        'targetPhaseId': target_id,
        'priority': len(existing) if priority is None else priority,
        'trigger': edge,
        **({'entryOffsetMs': elapsed} if elapsed else {}),
    })
    phase['transitions'] = existing
    return True


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--part', action='append', required=True, help='分段 encounter JSON，按时间顺序给')
    parser.add_argument('--link-action', type=int, required=True, help='第二段开场技能的 actionId')
    parser.add_argument('--link-bnpc', type=int, default=None, help='可选：限制触发来源 NPC 的 BNpcNameId（不是 gameId）')
    parser.add_argument('--recovery-action', type=int, help='后半漏读开场时的替代读条')
    parser.add_argument('--recovery-offset-ms', type=int, help='替代读条开始时已流逝的后半阶段时间')
    parser.add_argument('--restart-action', type=int, default=None,
                        help='可选：灭团/检查点重来后从初始阶段跳回末段首阶段的 actionId（默认同 --link-action）')
    parser.add_argument('--out', required=True)
    args = parser.parse_args()
    if (args.recovery_action is not None or args.recovery_offset_ms is not None) and (
            not args.recovery_action or args.recovery_action <= 0 or not args.recovery_offset_ms
            or args.recovery_offset_ms <= 0 or args.recovery_action in (args.link_action, args.restart_action)):
        parser.error('指定不同于开场读条的正数 recovery-action 和正数 recovery-offset-ms')

    parts = [load(p) for p in args.part]
    merged = parts[0]
    graph = merged['schedule']['phaseGraph']
    phases = graph['phases']
    initial_phase = phases[0]
    length = merged['schedule']['lengthMs']
    restart_action = args.restart_action if args.restart_action is not None else args.link_action

    for part in parts[1:]:
        offset = length
        part_length = part['schedule']['lengthMs']
        part_graph = part['schedule']['phaseGraph']

        # 阶段内偏移是「相对本阶段起点」的，必须保持在各自的战斗时间轴上；平移会让阶段时钟对不上。
        for phase in part_graph['phases']:
            limit = max((ev.get('offsetMs') or 0) for ev in phase.get('events') or []) if phase.get('events') else 0
            if limit >= part_length:
                raise SystemExit(
                    'part %s phase %s 的事件偏移 %dms 超出该段长度 %dms：阶段内偏移必须相对本段起点'
                    % (part.get('id'), phase['id'], limit, part_length))

        mapping = {}
        for index, phase in enumerate(part_graph['phases']):
            mapping[phase['id']] = 'p%d' % (len(phases) + index + 1)
        first_new_id = mapping[part_graph['phases'][0]['id']]
        rename_provenance(part, mapping)

        for phase in part_graph['phases']:
            phase['id'] = mapping[phase['id']]
            rename_ids(phase, mapping)

        for segment in part['schedule'].get('segments', []) or []:
            for key in ('startMs', 'endMs'):
                if isinstance(segment.get(key), int):
                    segment[key] += offset
            merged['schedule'].setdefault('segments', []).append(segment)

        append_transition(phases[-1], first_new_id, trigger(args.link_action, args.link_bnpc))
        # 检查点重来：阶段图复位到初始阶段后，用同一开场技能立刻跳回本段。
        # priority 取 -1，让职业轴生成器的典型路径仍按「前半 → 后半」顺序推进，不会跳过中间阶段。
        append_transition(initial_phase, first_new_id,
                          trigger(restart_action, args.link_bnpc), priority=-1)
        if args.recovery_action:
            for source in (phases[-1], initial_phase):
                append_transition(source, first_new_id, trigger(args.recovery_action, args.link_bnpc),
                                  priority=-2, elapsed=args.recovery_offset_ms)

        phases.extend(part_graph['phases'])
        length += part_length
        merged['unresolved'] = list(merged.get('unresolved') or []) + list(part.get('unresolved') or [])
        merged['evidence'] = list(merged.get('evidence') or []) + list(part.get('evidence') or []) + [{
            'kind': 'phase-merge',
            'claim': 'Merged consecutive FFLogs encounter %s after the previous part; phase offsets stay '
                     'relative to each part start (the phase clock resets on entry), only schedule segments '
                     'shift by %dms.' % (part.get('id'), offset),
            'sources': ['aeassist4-encounter-analysis-v1', part.get('id')],
            'metrics': {'segmentOffsetMs': offset, 'partLengthMs': part_length, 'phases': len(part_graph['phases'])},
        }]

    merged['schedule']['lengthMs'] = length
    save(args.out, merged)
    counts = ', '.join('%s=%d' % (p['id'], len(p.get('events') or [])) for p in phases)
    print('MERGED %s phases=%d lengthMs=%d events=%d (%s)' % (
        args.out, len(phases), length, sum(len(p.get('events') or []) for p in phases), counts))


if __name__ == '__main__':
    main()
