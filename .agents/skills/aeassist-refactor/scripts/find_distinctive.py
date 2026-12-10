"""For the 24 deleted files: find DISTINCTIVE declared member names (skip generic
ones) and report surviving .cs code that calls them. Extension methods and static
helpers are invoked by member name, so a type-name-only dead-code scan misses
them (the EpisodePolicyOptions / PlanConstraintKinds trap)."""
from __future__ import annotations

import os
import re
import subprocess

ROOT = os.getcwd()
LIST = ".tmp/refactor/whole/lists/src__AEAssist4.CombatRoutine.Ai.txt"
deleted = [l.strip() for l in open(LIST, encoding="utf-8") if l.strip() and not l.startswith("#")]

# names too generic to attribute to one type
GENERIC = set("""Create Apply Set Get Describe Format Score None Accepted Rejected Actions Status
Current Environment Evidence Slice New Run Load Read Write Add TryGet TryChoose IsEmpty Count
Length Version Hash Equals ToString Reset Clear Copy Build Parse Validate Compute Decide Observe
Update Advance Select With Of From To Is Has Can Should Contains TryAdd TryRemove TryRead
Equals TryParse ToArray ToString Combine Ensure Append Remove Insert Find Index At Item
Kind Value Key Name Id Data Result State Type Mode Flag Source Target Time Ms Duration
Begin End Start Stop Open Close Push Pop Peek Send Receive Next Previous First Last
Default Empty Zero One Min Max Sum Average Any All Try As IsLegal IsTerminal
""".split())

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
                surviving[rel] = open(p, encoding="utf-8", errors="replace").read().splitlines()
            except OSError:
                pass

# declared members: method-ish `Name(` after an access modifier, and property-ish `Name {`/`Name =>`
DECL = re.compile(
    r"^\s*(?:public|internal|protected)\s+(?:static\s+|readonly\s+|ref\s+|partial\s+|override\s+|virtual\s+|sealed\s+)*"
    r"[\w<>\[\]?.,\s]*?\b(\w+)\s*(?:\(|=>|\{)",
    re.M,
)

print("== distinctive members from deleted files still invoked by surviving code ==\n")
for f in deleted:
    r = subprocess.run(["git", "show", f"HEAD:{f}"], capture_output=True)
    if r.returncode != 0:
        continue
    src = r.stdout.decode("utf-8", errors="replace")
    names = {m.group(1) for m in DECL.finditer(src)} - GENERIC
    if not names:
        continue
    for n in sorted(names):
        if len(n) < 5:
            continue
        needle = re.compile(r"\.\s*" + re.escape(n) + r"\s*\(|(?<![\w.])" + re.escape(n) + r"\s*\(")
        hits = []
        for rel, lines in surviving.items():
            for i, line in enumerate(lines, 1):
                s = line.strip()
                if s.startswith("//"):
                    continue
                if needle.search(line):
                    hits.append(f"      {rel}:{i}: {s[:110]}")
                    if len(hits) >= 4:
                        break
            if len(hits) >= 4:
                break
        if hits:
            print(f"  {f}  ::  {n}()")
            for h in hits[:4]:
                print(h)
