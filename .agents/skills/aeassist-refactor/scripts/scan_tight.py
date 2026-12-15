"""Tight scan: only high-signal comment-convention violations (stage codes, dates, rounds, quotes, self-eval, migration, TODO)."""
import os, re, collections

ROOT = os.getcwd()
SKIP = {'.git', '.dsh', '.agents', '.tmp', 'obj', 'bin', 'Output', 'artifacts',
        'packages', 'node_modules', '.vs', 'TestResults', '.superpowers'}

PATTERNS = [
    (r'\bP2a?\b|\bP[0-9][a-z]?\b|\bPhase\s*[0-9]|\bD[0-9]\b|\bX[0-9]\b|\bE[0-9]\b|\bB[0-9]\b|\bG[0-9]\b|§[0-9]+', 'stage-code'),
    (r'20[0-9]{2}[-/年][0-9]{1,2}([-/月][0-9]{1,2})?|\b7\.[0-9]\b', 'date-version'),
    (r'本轮|这一版|这一轮|首版|上一版|上一轮|第[一二三四五六七八九十0-9]+轮|轮次|复盘|迭代[一二三四五六七八九十0-9]|这一批|这批', 'round'),
    (r'用户[：:]|用户原话|按用户|需求方|用户说|用户要求|评审', 'user-quote'),
    (r'自评|结论[:：]|效果不错|已经足够|可以了|达标了', 'self-eval'),
    (r'迁移|历史遗留|曾经|旧版|以前的实现|从.+迁到|遗留', 'migration'),
    (r'TODO|FIXME|HACK|XXX|待补|待办|临时方案|临时做法', 'todo'),
    (r'（当时|当时构建|当时实现|当时读数|历史读数|已下线|已删除|不再使用|不再接线', 'historical'),
]

def comments(path):
    try:
        text = open(path, encoding='utf-8-sig').read()
    except Exception:
        return []
    out, i, n = [], 0, len(text)
    while i < n:
        c = text[i]
        if c == '/' and i + 1 < n and text[i+1] == '/':
            j = text.find('\n', i)
            if j < 0: j = n
            out.append((text.count('\n', 0, i) + 1, text[i:j]))
            i = j
        elif c == '/' and i + 1 < n and text[i+1] == '*':
            j = text.find('*/', i + 2)
            j = n if j < 0 else j + 2
            out.append((text.count('\n', 0, i) + 1, text[i:j]))
            i = j
        elif c == '"':
            i += 1
            while i < n:
                if text[i] == '\\': i += 2; continue
                if text[i] == '"': i += 1; break
                i += 1
        else:
            i += 1
    return out

by_proj = collections.Counter(); by_file = collections.Counter(); kinds = collections.Counter()
hits = []
for base, dirs, files in os.walk(ROOT):
    dirs[:] = [d for d in dirs if d not in SKIP]
    for f in files:
        if not f.endswith('.cs'): continue
        if f.endswith('.g.cs') or f.endswith('.generated.cs') or 'AssemblyInfo' in f or 'AssemblyAttributes' in f: continue
        p = os.path.join(base, f)
        rel = os.path.relpath(p, ROOT).replace('\\', '/')
        parts = rel.split('/')
        if parts[0] == 'acr' and len(parts) >= 3 and parts[1] in ('src', 'test', 'tools'):
            proj = '/'.join(parts[:3])
        else:
            proj = '/'.join(parts[:2])
        for ln, txt in comments(p):
            for pat, kind in PATTERNS:
                m = re.search(pat, txt)
                if m:
                    by_proj[proj] += 1; by_file[rel] += 1; kinds[kind] += 1
                    hits.append((rel, ln, kind, m.group(0), txt.strip()[:130]))
                    break

print('=== per project ===')
for k, c in by_proj.most_common(): print(f'{c:5}  {k}')
print(f'\ntotal {sum(by_proj.values())} lines in {len(by_file)} files')
print('=== by kind ===')
for k, c in kinds.most_common(): print(f'{c:5}  {k}')
print('\n=== top 40 files ===')
for f, c in by_file.most_common(40): print(f'{c:4}  {f}')
out_path = os.path.join(ROOT, '.tmp/refactor/tight-hits.txt')
os.makedirs(os.path.dirname(out_path), exist_ok=True)
with open(out_path, 'w', encoding='utf-8') as fh:
    for rel, ln, kind, tok, txt in hits:
        fh.write(f'{rel}:{ln}\t{kind}\t{tok}\t{txt}\n')
print('\nfull -> .tmp/refactor/tight-hits.txt')
