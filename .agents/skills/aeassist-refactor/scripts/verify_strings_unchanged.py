"""Verify every string/char/verbatim literal is byte-identical between HEAD and worktree.

The comment-stripped check normalizes literal contents, so a "cleanup" that edits a
string literal (CLI flag text, i18n id, report label) would go unnoticed. This one
extracts the exact literal spellings (including escaped content) and compares.
"""
import argparse
import os
import re
import subprocess
import sys

LITERAL_RE = re.compile(
    r'@"(?:[^"]|"")*"'      # verbatim string
    r'|"(?:\\.|[^"\\])*"'   # normal / interpolated opening (content kept)
    r"|'(?:\\.|[^'\\])*'"   # char literal
)

def literals(src: str):
    out = []
    i, n = 0, len(src)
    while i < n:
        c = src[i]
        if c == '/' and i + 1 < n and src[i+1] == '/':
            j = src.find('\n', i); i = n if j < 0 else j; continue
        if c == '/' and i + 1 < n and src[i+1] == '*':
            j = src.find('*/', i + 2); i = n if j < 0 else j + 2; continue
        if c == '@' and i + 1 < n and src[i+1] == '"':
            j = i + 2
            while j < n:
                if src[j] == '"':
                    if j + 1 < n and src[j+1] == '"': j += 2; continue
                    j += 1; break
                j += 1
            out.append(src[i:j]); i = j; continue
        m = LITERAL_RE.match(src, i)
        if m and m.group(0)[0] in ('"', "'"):
            out.append(m.group(0)); i = m.end(); continue
        i += 1
    return out

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--root', default=os.getcwd())
    args = ap.parse_args()
    root = os.path.abspath(args.root)

    st = subprocess.run(['git', 'status', '--porcelain'], cwd=root,
                        capture_output=True, text=True).stdout.splitlines()
    modified = [l[3:] for l in st if 'D' not in l[:2] and '?' not in l[:2] and l[3:].endswith('.cs')]
    print(f"modified .cs files: {len(modified)}")
    diffs = []
    for path in modified:
        hb = subprocess.run(['git', 'show', f'HEAD:{path}'], cwd=root, capture_output=True)
        if hb.returncode != 0:
            continue
        wt = open(os.path.join(root, path), 'rb').read()
        h = literals(hb.stdout.decode('utf-8-sig', errors='replace'))
        w = literals(wt.decode('utf-8-sig', errors='replace'))
        if h != w:
            diffs.append((path, len(h), len(w)))
    print(f"files with STRING LITERAL differences: {len(diffs)}")
    for p, a, b in diffs:
        print(f"  LIT-DIFF {p} (HEAD {a} literals, worktree {b})")
    sys.exit(1 if diffs else 0)

if __name__ == '__main__':
    main()
