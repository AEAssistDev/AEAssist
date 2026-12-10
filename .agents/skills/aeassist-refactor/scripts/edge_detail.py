#!/usr/bin/env python3
"""For each suspicious research type, print references from files OUTSIDE
the research directories, so we can tell real reuse from name collisions."""
from __future__ import annotations

import json
import os
import re
from collections import defaultdict

ROOT = os.path.abspath(".")
EXCLUDE_DIRS = {
    ".git", ".dsh", ".agents", ".tmp", "obj", "bin", "Output", "artifacts", "packages",
    "node_modules", ".vs", "TestResults",
}
RESEARCH_DIR_MARKERS = (
    "/Diagnostics/", "/Learned/", "/LearnedCeiling/", "/LearnedLabels/",
    "/Pi0/", "/Policy/", "/RRead/", "/StateInjection/", "/Oracle/",
)
TYPE_KINDS = {"class", "interface", "struct", "record", "enum", "delegate"}
WORD = re.compile(r"[A-Za-z_][A-Za-z0-9_]*")
IDENT = re.compile(r"\b([A-Za-z_][A-Za-z0-9_]*)\b")

# types we suspect are entangled with production
SUSPECT = [
    "GenomeLoader", "LearnedCeilingReport", "BardOracleBeam",
    "Pi0Bootstrap", "Pi0Candidates", "Pi0Constants", "Pi0Lane",
    "Pi0RatioSummary", "Pi0ViolationMonitor",
    "GreedyReplicaReading", "LearnedPolicyConstants",
    "PrefixCostCommand", "PrefixReplay", "PrefixReplayRun", "PrefixReplayIdentity",
    "PrefixCostSet", "PrefixCostCut", "PrefixCostParse", "PrefixCostReport",
    "ReplayStateProbe", "ReplayStateRow",
    "DirectiveDagger", "G2CoordinateSearch",
    "AoeDamageFilter", "PolicyRotationHost", "SingleTargetScope",
    "EpisodePolicyOptions", "RatioCommand",
]


def strip(src: str) -> str:
    out, i, n = [], 0, len(src)
    while i < n:
        c = src[i]
        if c == "/" and i + 1 < n and src[i + 1] == "/":
            j = src.find("\n", i)
            if j == -1:
                break
            out.append("\n")
            i = j + 1
            continue
        if c == "/" and i + 1 < n and src[i + 1] == "*":
            j = src.find("*/", i + 2)
            end = n if j == -1 else j + 2
            out.append("\n" * src.count("\n", i, end))
            i = end
            continue
        if c in ('"', "'"):
            q = c
            i += 1
            while i < n:
                if src[i] == "\\":
                    i += 2
                    continue
                if src[i] == q:
                    i += 1
                    break
                i += 1
            out.append(" ")
            continue
        out.append(c)
        i += 1
    return "".join(out)


def is_research(rel: str) -> bool:
    return any(m in "/" + rel for m in RESEARCH_DIR_MARKERS)


def iter_cs():
    for dp, dn, fns in os.walk(ROOT):
        dn[:] = [d for d in dn if d not in EXCLUDE_DIRS]
        for fn in fns:
            if not fn.endswith(".cs"):
                continue
            full = os.path.join(dp, fn)
            rel = os.path.relpath(full, ROOT).replace("\\", "/")
            yield rel, full


def main():
    with open(".agents/cache/codemap/index.json", encoding="utf-8") as f:
        index = json.load(f)
    # name -> files that DECLARE a type of that name
    decl = defaultdict(set)
    for rel, info in index.get("files", {}).items():
        rel = rel.replace("\\", "/")
        for sym in info.get("s", []):
            if sym.get("k") in TYPE_KINDS:
                nm = (sym.get("n", "") or "").split("<")[0].strip()
                if WORD.fullmatch(nm or ""):
                    decl[nm].add(rel)

    refs = defaultdict(list)  # suspect name -> [(file, line, text)]
    for rel, full in iter_cs():
        try:
            with open(full, encoding="utf-8-sig", errors="replace") as f:
                lines = strip(f.read()).split("\n")
        except OSError:
            continue
        for ln, text in enumerate(lines, 1):
            for tok in IDENT.findall(text):
                if tok in SUSPECT:
                    refs[tok].append((rel, ln, text.strip()))

    for name in SUSPECT:
        print(f"=== {name}  (declared in: {', '.join(sorted(decl.get(name, []))) or '?'})")
        outside = [(r, l, t) for (r, l, t) in refs.get(name, []) if not is_research(r)]
        # de-dup identical lines
        seen = set()
        for r, l, t in sorted(outside):
            key = (r, t)
            if key in seen:
                continue
            seen.add(key)
            short = r.replace("tools/AEAssist4.BardAI.Trainer/", "").replace(
                "test/AEAssist4.CombatRoutine.Fidelity/", "FID/").replace(
                "test/AEAssist4.CombatRoutine.Tests/", "TST/")
            print(f"   {short}:{l}: {t[:150]}")
        if not outside:
            print("   (no references outside research dirs)")
        print()


if __name__ == "__main__":
    main()
