"""The 24 deleted Ai/Planning files were classified dead by TYPE NAME only.
Extension methods / static helpers are called by METHOD name, so the type-name
scan misses them (same trap as EpisodePolicyOptions.ToPolicyOptions).
This script extracts member names declared in those 24 files (from HEAD) and
reports any identifier that surviving .cs files still invoke."""
from __future__ import annotations

import os
import re
import subprocess
import sys

ROOT = os.getcwd()
LIST = ".tmp/refactor/whole/lists/src__AEAssist4.CombatRoutine.Ai.txt"

deleted = [l.strip() for l in open(LIST, encoding="utf-8") if l.strip() and not l.startswith("#")]

# collect all surviving .cs text (code, comments kept; we then check both)
surviving: dict[str, str] = {}
for dp, dn, fns in os.walk(ROOT):
    dn[:] = [d for d in dn if d not in {".git", ".dsh", ".agents", ".tmp", "obj", "bin", "Output", "artifacts", ".superpowers", "node_modules", ".vs"}]
    for fn in fns:
        if fn.endswith(".cs"):
            p = os.path.join(dp, fn)
            rel = os.path.relpath(p, ROOT).replace("\\", "/")
            if rel in deleted:
                continue
            try:
                surviving[rel] = open(p, encoding="utf-8", errors="replace").read()
            except OSError:
                pass

# member-name patterns from a class body
METHOD = re.compile(r"\b(?:public|internal|protected|private)\s+(?:static\s+)?(?:readonly\s+|ref\s+|partial\s+)*[\w<>\[\]?,.\s]+?\s+(\w+)\s*\(")
PROP = re.compile(r"\b(?:public|internal|protected|private)\s+(?:static\s+)?(?:readonly\s+)?[\w<>\[\]?,.\s]+?\s+(\w+)\s*(?:=>|\{)")
EXT = re.compile(r"\b(?:public|internal)\s+static\s+[\w<>\[\]?,.\s]+?\s+(\w+)\s*\(\s*this\s")

IGNORE = {"ToString", "Equals", "GetHashCode", "GetType", "Dispose", "Deconstruct",
          "op_Equality", "op_Inequality", "op_Implicit", "op_Explicit"}

print(f"deleted files: {len(deleted)}, surviving .cs: {len(surviving)}\n")
for f in deleted:
    r = subprocess.run(["git", "show", f"HEAD:{f}"], capture_output=True)
    if r.returncode != 0:
        print(f"  !! no HEAD blob for {f}")
        continue
    src = r.stdout.decode("utf-8", errors="replace")
    names = set()
    for pat in (METHOD, PROP, EXT):
        names.update(m.group(1) for m in pat.finditer(src))
    names -= IGNORE
    # find invocations / member accesses in surviving code
    hits: list[str] = []
    for n in sorted(names):
        if len(n) < 3:
            continue
        # `.Name` or `Name(` usage
        needle = re.compile(r"(?:\.\s*" + re.escape(n) + r"\b)|\b" + re.escape(n) + r"\s*\(")
        for rel, text in surviving.items():
            for i, line in enumerate(text.splitlines(), 1):
                s = line.strip()
                if s.startswith("//") or s.startswith("*") or s.startswith("///"):
                    continue
                if needle.search(line):
                    hits.append(f"      {rel}:{i}: {s[:130]}")
                    break
    if hits:
        print(f"  {f}: {len(names)} declared members, {len(hits)} surviving usages")
        for h in hits[:12]:
            print(h)
