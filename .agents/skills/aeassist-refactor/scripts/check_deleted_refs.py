import re
from pathlib import Path

root = Path(r"G:\Work\AEAssist4")
delete = [
    line.strip().replace("\\", "/")
    for line in (root / ".tmp/refactor/delete-list.txt").read_text(encoding="utf-8").splitlines()
    if line.strip() and not line.startswith("#")
]
names = {}
for p in delete:
    b = Path(p).name
    names.setdefault(b, []).append(p)
    s = Path(p).stem
    if len(s) > 10:
        names.setdefault(s, []).append(p)

SKIP = {".git", ".dsh", ".agents", ".tmp", "obj", "bin", "Output", "artifacts", "node_modules",
        ".vs", "TestResults", ".superpowers", "packages"}
roots = ["docs", "openspec", "src", "tools", "test", "config", "AGENTS.md"]
exts = {".md", ".txt", ".json", ".ps1", ".yml", ".yaml", ""}

print("=== doc/tool text referencing a DELETED file name ===")
count = 0
for base in roots:
    p0 = root / base
    files = [p0] if p0.is_file() else [p for p in p0.rglob("*") if p.is_file()]
    for p in files:
        if p.suffix.lower() not in exts:
            continue
        if any(part in SKIP for part in p.relative_to(root).parts):
            continue
        rel = p.relative_to(root).as_posix()
        for i, line in enumerate(p.read_text(encoding="utf-8-sig", errors="replace").splitlines(), 1):
            for nm in names:
                if nm in line:
                    print(f"{rel}:{i}  [{nm}]\n    {line.strip()[:200]}")
                    count += 1
                    break
print(f"total lines: {count}")
