"""Compare comment-stripped code tokens between HEAD and worktree for every modified .cs.

Report files where code (not comments) differs. Pure-comment edits must produce no output.
"""
import argparse
import os
import re
import subprocess
import sys

def strip(src: str) -> str:
    """Remove // line comments, /* */ block comments, and string/char/verbatim literals content,
    keeping only identifier-ish code tokens. Ignores whitespace differences."""
    out = []
    i, n = 0, len(src)
    while i < n:
        c = src[i]
        # line comment
        if c == '/' and i + 1 < n and src[i+1] == '/':
            j = src.find('\n', i)
            i = n if j < 0 else j
            continue
        # block comment
        if c == '/' and i + 1 < n and src[i+1] == '*':
            j = src.find('*/', i + 2)
            i = n if j < 0 else j + 2
            continue
        # verbatim string @"..."
        if c == '@' and i + 1 < n and src[i+1] == '"':
            i += 2
            while i < n:
                if src[i] == '"':
                    if i + 1 < n and src[i+1] == '"':
                        i += 2
                        continue
                    i += 1
                    break
                i += 1
            out.append(' STR ')
            continue
        # interpolated / normal string
        if c == '"':
            i += 1
            while i < n:
                if src[i] == '\\':
                    i += 2
                    continue
                if src[i] == '"':
                    i += 1
                    break
                i += 1
            out.append(' STR ')
            continue
        # char literal
        if c == "'":
            i += 1
            while i < n:
                if src[i] == '\\':
                    i += 2
                    continue
                if src[i] == "'":
                    i += 1
                    break
                i += 1
            out.append(' CHR ')
            continue
        out.append(c)
        i += 1
    text = ''.join(out)
    # keep identifiers, numbers, and punctuation; drop whitespace
    return re.sub(r'\s+', '', text)

def head_blob(root: str, path: str) -> bytes | None:
    r = subprocess.run(['git', 'show', f'HEAD:{path}'], cwd=root, capture_output=True)
    return r.stdout if r.returncode == 0 else None

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--root', default=os.getcwd())
    args = ap.parse_args()
    root = os.path.abspath(args.root)

    st = subprocess.run(['git', 'status', '--porcelain'], cwd=root,
                        capture_output=True, text=True).stdout.splitlines()
    modified = []
    for line in st:
        # ' M path' or 'M  path' or ' D' etc.
        code = line[:2]
        path = line[3:]
        if 'D' in code or '?' in code or not path.endswith('.cs'):
            continue
        modified.append((code.strip(), path))
    print(f"modified .cs files: {len(modified)}")
    diffs = []
    for code, path in modified:
        hb = head_blob(root, path)
        if hb is None:
            print(f"  NEW (no HEAD): {path}")
            continue
        try:
            wt = open(os.path.join(root, path), 'rb').read()
        except OSError as e:
            print(f"  READFAIL {path}: {e}")
            continue
        h = strip(hb.decode('utf-8-sig', errors='replace'))
        w = strip(wt.decode('utf-8-sig', errors='replace'))
        if h != w:
            diffs.append(path)
    print(f"files with CODE (comment-stripped) differences: {len(diffs)}")
    for d in diffs:
        print(f"  CODE-DIFF {d}")
    sys.exit(1 if diffs else 0)

if __name__ == '__main__':
    main()
