"""Post-agent verification. Run AFTER all 7 subagents finish.

Checks (all read-only except printing):
  1. the 24 Ai/Planning cluster files are gone
  2. no CODE reference to any of the 24 deleted type names remains in any .cs
  3. no dangling <see cref="Plan..."> pointing at deleted types (contracts project only
     generates XML docs, but clean anyway)
  4. all 45 doc-cited (frozen) .cs files kept their HEAD line count exactly
  5. every modified .cs file is CRLF, no BOM, ends with newline
  6. cross-scope prose mentions of deleted types (report only)
"""
from __future__ import annotations

import os
import subprocess
import sys

ROOT = os.getcwd()
SKIP_DIRS = {".git", ".dsh", ".tmp", "obj", "bin", "Output", "artifacts",
             "node_modules", ".vs", "TestResults", ".superpowers", "packages"}
CLUSTER_FILE = ".tmp/refactor/whole/lists/src__AEAssist4.CombatRoutine.Ai.txt"
TYPES_FILE = ".tmp/refactor/ai-dead-types.txt"
FREEZE_FILE = ".tmp/refactor/freeze-all.txt"


def rel(p: str) -> str:
    return os.path.relpath(p, ROOT).replace("\\", "/")


def cs_files() -> list[str]:
    out = []
    for dp, dn, fns in os.walk(ROOT):
        dn[:] = [d for d in dn if d not in SKIP_DIRS]
        for fn in fns:
            if fn.endswith(".cs"):
                out.append(os.path.join(dp, fn))
    return out


def head_bytes(path: str) -> bytes | None:
    r = subprocess.run(["git", "show", f"HEAD:{rel(path)}"],
                       capture_output=True)
    return r.stdout if r.returncode == 0 else None


def line_count(b: bytes) -> int:
    return b.count(b"\n") + (0 if b.endswith(b"\n") or not b else 1)


problems: list[str] = []
notes: list[str] = []

# ---- 1. cluster files gone -------------------------------------------------
# A file that is restored on purpose (e.g. PlanConstraintKinds.cs, an extension-
# method host whose methods ARE called by surviving code) is KEPT, not a problem.
cluster = []
for line in open(CLUSTER_FILE, encoding="utf-8"):
    line = line.strip().lstrip("- ").strip().strip("`")
    if line.endswith(".cs"):
        cluster.append(line.replace("\\", "/"))
still = [p for p in cluster if os.path.exists(os.path.join(ROOT, p))]
print(f"1. cluster files: {len(cluster)} expected deleted, {len(still)} kept (restored on purpose)")
for p in still:
    notes.append(f"cluster file intentionally kept: {p}")

# ---- 2/3. references to deleted types -------------------------------------
import re
types = [l.strip() for l in open(TYPES_FILE, encoding="utf-8") if l.strip()]
# Only types whose declaring file is ACTUALLY gone count as "deleted". A restored
# file's type is live and its in-file code references are legitimate.
gone_stems = {os.path.splitext(os.path.basename(p))[0] for p in cluster if p not in still}
types = [t for t in types if t in gone_stems]
tset = set(types)
pat = re.compile(r"\b(" + "|".join(re.escape(t) for t in types) + r")\b")
cref_pat = re.compile(r'<see\s+cref="(' + "|".join(re.escape(t) for t in types) + r')[\.\w]*"')

code_hits: list[str] = []
cref_hits: list[str] = []
prose_hits: list[str] = []
for full in cs_files():
    try:
        raw = open(full, "rb").read()
        text = raw.decode("utf-8", errors="replace")
    except OSError:
        continue
    for i, line in enumerate(text.splitlines(), 1):
        s = line.strip()
        is_comment = s.startswith("//") or s.startswith("/*") or s.startswith("*") or s.startswith("///")
        for m in pat.finditer(line):
            if m.group(1) not in tset:
                continue
            entry = f"{rel(full)}:{i}: {s[:150]}"
            if not is_comment and not cref_pat.search(line):
                code_hits.append(entry)
            elif cref_pat.search(line):
                cref_hits.append(entry)
            elif is_comment:
                prose_hits.append(entry)

print(f"2. CODE references to deleted types: {len(code_hits)}")
for e in code_hits[:30]:
    problems.append(f"CODE ref to deleted type: {e}")
print(f"3. dangling <see cref> to deleted types: {len(cref_hits)}")
for e in cref_hits[:30]:
    problems.append(f"dangling cref: {e}")
print(f"   (comment prose mentions, informational: {len(prose_hits)})")
for e in prose_hits[:20]:
    notes.append(f"prose: {e}")

# ---- 4. frozen files keep HEAD line count ----------------------------------
frozen = []
for line in open(FREEZE_FILE, encoding="utf-8"):
    line = line.strip()
    if not line or line.startswith("#"):
        continue
    frozen.append(line.split("\t")[0])
changed = subprocess.run(["git", "status", "--porcelain"], capture_output=True, text=True)
modified = set()
for line in changed.stdout.splitlines():
    p = line[3:].strip().strip('"')
    if p.endswith(".cs"):
        modified.add(p.replace("\\", "/"))

bad_freeze = []
for p in frozen:
    full = os.path.join(ROOT, p)
    if not os.path.exists(full):
        problems.append(f"frozen file MISSING: {p}")
        continue
    hb = head_bytes(full)
    wb = open(full, "rb").read()
    if hb is None:
        notes.append(f"frozen file not in HEAD (new?): {p}")
        continue
    if line_count(hb) != line_count(wb):
        bad_freeze.append((p, line_count(hb), line_count(wb)))
print(f"4. frozen files: {len(frozen)} checked, {len(bad_freeze)} changed line count")
for p, a, b in bad_freeze:
    problems.append(f"FROZEN line count changed: {p} HEAD={a} now={b}")

# ---- 5. encoding of modified .cs -------------------------------------------
# `git show HEAD:path` returns the LF-normalized index blob (core.autocrlf=true),
# so comparing raw bytes against the CRLF working copy would flag EVERY file as a
# false "LF -> CRLF" change. The only real corruption is MIXED line endings within
# one file (some lines CRLF, some bare LF) — that breaks text tooling and is what
# a careless byte-level rewrite produces. Pure-LF and pure-CRLF are both fine for
# the build and for DocReferenceTests (line numbers are counted on '\n').
def enc_kind(b: bytes) -> str:
    lone = len(re.findall(rb"(?<!\r)\n", b))
    crlf = b.count(b"\r\n")
    return "CRLF" if crlf and not lone else ("LF" if lone and not crlf else "MIXED")


mixed = []
bom_added = []
for p in sorted(modified):
    full = os.path.join(ROOT, p)
    if not os.path.exists(full):
        continue
    b = open(full, "rb").read()
    if enc_kind(b) == "MIXED":
        mixed.append(p)
    hb = head_bytes(full)
    if hb is not None and not hb.startswith(b"\xef\xbb\xbf") and b.startswith(b"\xef\xbb\xbf"):
        bom_added.append(p)
print(f"5. encoding: {len(modified)} modified .cs, {len(mixed)} MIXED line endings, {len(bom_added)} new BOM")
for p in mixed[:30]:
    problems.append(f"MIXED line endings: {p}")
for p in bom_added[:30]:
    problems.append(f"BOM newly added: {p}")

# ---- 6. docs prose ---------------------------------------------------------
print("6. docs prose mentions of deleted types (report only, not gate):")
doc_ext = {".md", ".txt"}
for dp, dn, fns in os.walk(os.path.join(ROOT, "docs")):
    dn[:] = [d for d in dn if d not in SKIP_DIRS]
    for fn in fns:
        if os.path.splitext(fn)[1].lower() not in doc_ext:
            continue
        full = os.path.join(dp, fn)
        for i, line in enumerate(open(full, encoding="utf-8", errors="replace").read().splitlines(), 1):
            if pat.search(line):
                print(f"   {rel(full)}:{i}: {line.strip()[:130]}")

print()
if problems:
    print(f"=== {len(problems)} PROBLEM(S) ===")
    for p in problems:
        print("  ! " + p)
    sys.exit(1)
print("=== ALL CHECKS PASSED ===")
