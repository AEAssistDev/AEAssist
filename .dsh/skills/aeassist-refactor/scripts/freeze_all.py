"""Build a conservative freeze list: every .cs file whose line numbers are cited by docs.

Docs use two shapes:
  1) `path/to/File.cs:123`  (full or relative path)
  2) `File.cs:123`          (bare filename, resolved by DocReferenceTests via filename search)
  3) a bare `:123` on a line that also names one `File.cs`
We freeze ALL .cs files that could be the target, so no agent needs to guess.
"""
from __future__ import annotations

import os
import re
from collections import defaultdict

ROOT = os.getcwd()
SKIP_DIRS = {".git", ".dsh", ".tmp", "obj", "bin", "Output", "artifacts",
             "node_modules", ".vs", "TestResults", ".superpowers", "packages"}
DOC_EXT = {".md", ".txt", ".json", ".yml", ".yaml"}

# gather all .cs files (repo-relative, forward slashes)
cs_files: list[str] = []
for dirpath, dirnames, filenames in os.walk(ROOT):
    dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
    for fn in filenames:
        if fn.endswith(".cs"):
            rel = os.path.relpath(os.path.join(dirpath, fn), ROOT).replace("\\", "/")
            cs_files.append(rel)
by_basename: dict[str, list[str]] = defaultdict(list)
for p in cs_files:
    by_basename[os.path.basename(p)].append(p)

frozen: dict[str, set[str]] = defaultdict(set)   # path -> reasons
doc_files: list[str] = []
for dirpath, dirnames, filenames in os.walk(ROOT):
    dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
    for fn in filenames:
        if os.path.splitext(fn)[1].lower() in DOC_EXT:
            doc_files.append(os.path.join(dirpath, fn))

path_ref = re.compile(r"`([A-Za-z0-9_.\-/]+\.cs):(\d+)(?:-(\d+))?`")
any_cs_name = re.compile(r"([A-Za-z0-9_.\-]+\.cs)")
bare_line = re.compile(r"(?<![\d:])`:(\d+)`")

for df in doc_files:
    try:
        lines = open(df, encoding="utf-8", errors="replace").read().splitlines()
    except OSError:
        continue
    rel_df = os.path.relpath(df, ROOT).replace("\\", "/")
    for i, line in enumerate(lines, 1):
        hits = list(path_ref.finditer(line))
        if hits:
            for m in hits:
                cited = m.group(1)
                n = m.group(2)
                if cited in by_basename:
                    targets = by_basename[cited]
                else:
                    norm = cited.replace("\\", "/")
                    targets = [p for p in cs_files if p == norm or p.endswith("/" + norm)]
                if not targets:
                    targets = by_basename.get(os.path.basename(cited), [])
                for t in targets:
                    frozen[t].add(f"{rel_df}:{i} (path ref :{n})")
        # bare `:NN` on a line that names exactly one .cs file
        elif any_cs_name.search(line) and bare_line.search(line):
            names = set(m.group(1) for m in any_cs_name.finditer(line))
            nn = bare_line.search(line).group(1)
            if len(names) == 1:
                nm = next(iter(names))
                for t in by_basename.get(nm, []):
                    frozen[t].add(f"{rel_df}:{i} (bare ref :{nn})")

out = ".tmp/refactor/freeze-all.txt"
os.makedirs(os.path.dirname(out), exist_ok=True)
with open(out, "w", encoding="utf-8") as f:
    f.write("# Conservative freeze list: .cs files whose line numbers are cited by docs.\n")
    f.write("# RULE: keep the TOTAL LINE COUNT unchanged (same-line replacements only).\n")
    f.write("# Files NOT on this list may have comment lines added/removed freely.\n")
    f.write(f"# frozen={len(frozen)} of {len(cs_files)} .cs files\n\n")
    for p in sorted(frozen):
        f.write(f"{p}\t{'; '.join(sorted(frozen[p]))}\n")

print(f"frozen={len(frozen)} of {len(cs_files)} .cs files -> {out}")
# per-scope counts
scopes = {
    "agent1 Ai": "src/AEAssist4.CombatRoutine.Ai/",
    "agent2 ACR": "src/AEAssist.ACR.BardAI/",
    "agent3 Core": "src/AEAssist4/",
    "agent4 Trainer": "tools/AEAssist4.BardAI.Trainer/",
    "agent5 Tests": "test/AEAssist4.CombatRoutine.Tests/",
    "agent6 OtherTests": ("test/AEAssist4.Simulation/", "test/AEAssist4.Simulator/",
                          "test/AEAssist4.CombatRoutine.Fidelity/", "test/AEAssist4.Analyzers.Tests/",
                          "test/AEAssist4.CombatRoutine.Benchmarks/"),
    "agent7 Libs": ("src/AEAssist4.CombatRoutine.Contracts/", "src/AEAssist4.ImGuiEx/",
                    "src/AEAssist4.Analyzers/", "src/AEAssist4.Loader/", "src/AEAssist4.BardAI.Codegen/",
                    "tools/AEAssist4.CombatRoutine.DataPipeline/", "tools/AEAssist4.CombatRoutine.Training/",
                    "tools/AEAssist4.Timeline.Validator/"),
}
for name, prefix in scopes.items():
    prefixes = (prefix,) if isinstance(prefix, str) else prefix
    n = sum(1 for p in frozen if any(p.startswith(x) for x in prefixes))
    print(f"  {name}: frozen={n}")
