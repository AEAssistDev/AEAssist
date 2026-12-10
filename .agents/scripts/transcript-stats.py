"""统计 Antigravity 会话 transcript 的 token / step / 工具使用指标，用来复测 agent 工作流改进效果。

用法：python .agents/scripts/transcript-stats.py [工作区关键字=AEAssist4] [--since=YYYY-MM-DD] [--skip=<会话ID>]
目标值见根 AGENTS.md 的「工具规程」：每 step 上下文中位 < 80k、首次编辑前 step < 12、不带区间 read < 35%。
"""
import json, ast, re, glob, os, sys, collections, datetime, statistics as st

BRAIN = os.path.join(os.path.expanduser('~'), '.gemini', 'antigravity', 'brain')
KEYWORD = next((a for a in sys.argv[1:] if not a.startswith('--')), 'AEAssist4')
SINCE = next((a.split('=', 1)[1] for a in sys.argv[1:] if a.startswith('--since=')), None)
SELF = next((a.split('=', 1)[1] for a in sys.argv[1:] if a.startswith('--skip=')), '')

def parse_calls(s):
    if not s:
        return []
    if isinstance(s, list):
        return s
    try:
        return ast.literal_eval(s)
    except Exception:
        return [{'name': n, 'args': {}} for n in re.findall(r"'name': '([^']+)'", s)]

def ts(x):
    return datetime.datetime.fromisoformat(x.replace('Z', '+00:00'))

convs = []
for f in glob.glob(os.path.join(BRAIN, '*', '.system_generated', 'logs', 'transcript.jsonl')):
    cid = f.split(os.sep)[-4]
    if cid == SELF:
        continue
    rows = []
    with open(f, encoding='utf-8', errors='replace') as fh:
        for l in fh:
            try:
                rows.append(json.loads(l))
            except Exception:
                pass
    if not rows:
        continue
    blob_head = ' '.join(str(r.get('content', ''))[:4000] for r in rows[:30]) + ' '.join(str(r.get('tool_calls', ''))[:2000] for r in rows[:30])
    if KEYWORD not in blob_head:
        continue
    if SINCE and rows[0].get('created_at', '')[:10] < SINCE:
        continue
    convs.append((cid, rows))

print(KEYWORD, 'conversations:', len(convs))
agg = collections.Counter()
tool_count = collections.Counter()
tool_bytes = collections.Counter()
calls_per_step = collections.Counter()
per_conv = []
read_paths_total = collections.Counter()
cmd_patterns = collections.Counter()
nonzero_exit = 0
build_cmds = 0
first_steps_tools = collections.Counter()
agents_reads = collections.Counter()
for cid, rows in convs:
    planner = [r for r in rows if r['type'] == 'PLANNER_RESPONSE']
    ctx = [(r.get('input_tokens') or 0) + (r.get('cache_read_tokens') or 0) for r in planner]
    out = sum((r.get('output_tokens') or 0) for r in planner)
    users = [r for r in rows if r['type'] == 'USER_INPUT']
    t0, t1 = ts(rows[0]['created_at']), ts(rows[-1]['created_at'])
    reads = collections.Counter()
    pending = []
    nsteps_before_first_edit = None
    stepno = 0
    for r in rows:
        if r['type'] == 'PLANNER_RESPONSE':
            stepno += 1
            calls = parse_calls(r.get('tool_calls'))
            calls_per_step[min(len(calls), 5)] += 1
            pending = list(calls)
            for c in calls:
                n = c.get('name', '?')
                tool_count[n] += 1
                a = c.get('args', {}) or {}
                if n in ('edit_file', 'write_file') and nsteps_before_first_edit is None:
                    nsteps_before_first_edit = stepno
                if stepno <= 8:
                    first_steps_tools[n] += 1
                if n == 'read_file':
                    p = str(a.get('Path', '')).strip('"').lower().replace('\\\\', '\\')
                    reads[p] += 1
                    read_paths_total[p] += 1
                    if p.endswith('agents.md'):
                        agents_reads[p] += 1
                    if 'StartLine' not in a and 'EndLine' not in a:
                        agg['read_full'] += 1
                    agg['read_all'] += 1
                if n == 'run_command':
                    cl = str(a.get('CommandLine', ''))
                    if re.search(r'Get-ChildItem[^|;]*-Recurse', cl, re.I): cmd_patterns['gci -Recurse'] += 1
                    if re.search(r'Select-String', cl, re.I): cmd_patterns['Select-String'] += 1
                    if re.search(r'git grep', cl, re.I): cmd_patterns['git grep'] += 1
                    if re.search(r'\brg\b', cl): cmd_patterns['rg'] += 1
                    if re.search(r'dotnet build', cl, re.I): cmd_patterns['dotnet build'] += 1
                    if re.search(r'dotnet test|Tests\.exe', cl, re.I): cmd_patterns['dotnet test/exe'] += 1
                    if re.search(r'build-release', cl, re.I): cmd_patterns['build-release'] += 1
                    if re.search(r'AEAssist4\.sln|AEAssist\.ACR\.sln', cl, re.I): cmd_patterns['full .sln build/test'] += 1
                    if re.search(r'&&|\|\||\bhead\b|\btail\b|\bgrep\b|\bcat\b', cl): cmd_patterns['posix-ism'] += 1
        elif r['type'] == 'GENERIC' and pending:
            c = pending.pop(0)
            content = str(r.get('content', ''))
            tool_bytes[c.get('name', '?')] += len(content)
            if c.get('name') == 'run_command':
                m = re.search(r'exited with code (-?\d+)', content)
                if m and m.group(1) != '0':
                    nonzero_exit += 1
                if 'background task' in content:
                    agg['cmd_backgrounded'] += 1
    rep = sum(v - 1 for v in reads.values() if v > 1)
    per_conv.append(dict(cid=cid, steps=len(planner), users=len(users), ctx_sum=sum(ctx), ctx_max=max(ctx) if ctx else 0,
                         ctx_med=st.median(ctx) if ctx else 0, out=out, mins=(t1 - t0).total_seconds() / 60,
                         rereads=rep, first_edit=nsteps_before_first_edit))

def pct(xs, p):
    xs = sorted(xs); return xs[int(len(xs) * p)] if xs else 0

print('\n== per conversation (n=%d)' % len(per_conv))
for k in ['steps', 'ctx_sum', 'ctx_max', 'ctx_med', 'out', 'mins', 'rereads']:
    xs = [c[k] for c in per_conv]
    print(f'{k:8} median={st.median(xs):>12,.0f}  p90={pct(xs,.9):>12,.0f}  max={max(xs):>12,.0f}  sum={sum(xs):>14,.0f}')
fe = [c['first_edit'] for c in per_conv if c['first_edit']]
print('steps before first edit: median', st.median(fe), 'p90', pct(fe, .9), 'n', len(fe))
print('\n== calls per planner step (5 = 5+)'); tot = sum(calls_per_step.values())
for k in sorted(calls_per_step): print(f'  {k}: {calls_per_step[k]} ({calls_per_step[k]/tot:.1%})')
print('\n== tool counts / result bytes')
for n, c in tool_count.most_common(20): print(f'  {n:22} calls={c:6} resultKB={tool_bytes[n]/1024:10,.0f}')
print('\n== read_file: all=%d full(no range)=%d' % (agg['read_all'], agg['read_full']))
print('top re-read paths:')
for p, c in read_paths_total.most_common(15): print(f'  {c:4} {p}')
print('AGENTS.md reads:', sum(agents_reads.values()), 'distinct', len(agents_reads))
for p, c in agents_reads.most_common(8): print(f'  {c:4} {p}')
print('\n== run_command patterns', dict(cmd_patterns))
print('nonzero exit:', nonzero_exit, ' backgrounded:', agg['cmd_backgrounded'])
print('\n== tools in first 8 steps', first_steps_tools.most_common(12))
print('\n== top 10 costliest conversations (ctx_sum)')
for c in sorted(per_conv, key=lambda c: -c['ctx_sum'])[:10]:
    print(f"  {c['cid']} steps={c['steps']} ctxsum={c['ctx_sum']:,} ctxmax={c['ctx_max']:,} mins={c['mins']:.0f} rereads={c['rereads']}")
