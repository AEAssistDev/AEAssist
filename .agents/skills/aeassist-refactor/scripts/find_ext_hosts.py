"""For each of the 24 deleted Ai/Planning files, list extension methods and
DISTINCTIVE member names, then check if surviving .cs code still calls them.
Generic names (Create/Apply/Set/...) are filtered out to kill the noise."""
from __future__ import annotations

import os
import re
import subprocess

ROOT = os.getcwd()
LIST = ".tmp/refactor/whole/lists/src__AEAssist4.CombatRoutine.Ai.txt"
deleted = [l.strip() for l in open(LIST, encoding="utf-8") if l.strip() and not l.startswith("#")]

GENERIC = {"Create", "Apply", "Set", "Get", "Describe", "Format", "Score", "None",
           "Accepted", "Rejected", "Actions", "Status", "Current", "Environment",
           "Evidence", "Slice", "Format", "New", "Run", "Load", "Read", "Write",
           "Add", "TryGet", "TryChoose", "IsEmpty", "Count", "Length", "Version",
           "Hash", "Equals", "ToString", "Reset", "Clear", "Copy", "Build", "Parse",
           "Validate", "Compute", "Decide", "Observe", "Update", "Advance", "Select",
           "With", "Of", "From", "To", "Is", "Has", "Can", "Should"}

surviving: dict[str, list[str]] = {}
for dp, dn, fns in os.walk(ROOT):
    dn[:] = [d for d in dn if d not in {".git", ".dsh", ".agents", ".tmp", "obj", "bin", "Output", "artifacts", ".superpowers", "node_modules", ".vs"}]
    for fn in fns:
        if fn.endswith(".cs"):
            p = os.path.join(dp, fn)
            rel = os.path.relpath(p, ROOT).replace("\\", "/")
            if rel in deleted:
                continue
            try:
                surviving[rel] = [l for l in open(p, encoding="utf-8", errors="replace").read().splitlines()]
            except OSError:
                pass

EXT = re.compile(r"\bpublic\s+static\s+[\w<>\[\]?,.\s]+?\s+(\w+)\s*\(\s*this\s")
MEMBER = re.compile(r"^\s*(?:public|internal)\s+(?:static\s+)?(?:readonly\s+)?[\w<>\[\]?,.\s]+?\s+(\w+)\s*(?:\(|=|\{|;)", re.M)

print("== extension methods in deleted files still called by surviving code ==\n")
found_any = False
for f in deleted:
    r = subprocess.run(["git", "show", f"HEAD:{f}"], capture_output=True)
    if r.returncode != 0:
        continue
    src = r.stdout.decode("utf-8", errors="replace")
    ext_names = set(m.group(1) for m in EXT.finditer(src))
    if not ext_names:
        continue
    print(f"  {f}: extension methods = {sorted(ext_names)}")
    for n in sorted(ext_names):
        needle = re.compile(r"\.\s*" + re.escape(n) + r"\s*\(")
        hits = []
        for rel, lines in surviving.items():
            for i, line in enumerate(lines, 1):
                s = line.strip()
                if s.startswith("//"):
                    continue
                if needle.search(line):
                    hits.append(f"      {rel}:{i}: {s[:110]}")
                    if len(hits) >= 6:
                        break
            if len(hits) >= 6:
                break
        if hits:
            found_any = True
            print(f"    .{n}(  -> {len(hits)} call sites")
            for h in hits[:6]:
                print(h)
if not found_any:
    print("  (none)")
