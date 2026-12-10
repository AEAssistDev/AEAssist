import re
from pathlib import Path

root = Path(r"G:\Work\AEAssist4")
delete = set(
    line.strip().replace("\\", "/")
    for line in (root / ".tmp/refactor/delete-list.txt").read_text(encoding="utf-8").splitlines()
    if line.strip() and not line.startswith("#")
)
SKIP = {"obj", "bin", "Output", "artifacts", ".git", ".dsh", ".agents", ".tmp", "packages",
        "node_modules", ".vs", "TestResults", ".superpowers"}
ns_pat = re.compile(r"^\s*namespace\s+([A-Za-z_][A-Za-z0-9_.]*)\s*;", re.M)
using_pat = re.compile(r"^\s*using\s+(?:static\s+)?([A-Za-z_][A-Za-z0-9_.]*)\s*;", re.M)

all_cs = [p for p in root.rglob("*.cs") if not any(part in SKIP for part in p.parts)]
surviving = [p for p in all_cs if p.relative_to(root).as_posix() not in delete]

alive_ns = set()
for p in surviving:
    alive_ns.update(ns_pat.findall(p.read_text(encoding="utf-8-sig", errors="replace")))

problems = []
for p in surviving:
    rel = p.relative_to(root).as_posix()
    text = p.read_text(encoding="utf-8-sig", errors="replace")
    for u in using_pat.findall(text):
        if u.startswith("AEAssist4.BardAI.Trainer") and u not in alive_ns:
            problems.append((rel, u))

print(f"surviving cs={len(surviving)} alive trainer namespaces={sorted(n for n in alive_ns if n.startswith('AEAssist4.BardAI.Trainer'))}")
print(f"dangling using directives: {len(problems)}")
for rel, u in sorted(set(problems)):
    print(f"    {rel}  ->  using {u};")
