import re
from pathlib import Path

root = Path(r"G:\Work\AEAssist4")
delete = set(
    line.strip().replace("\\", "/")
    for line in (root / ".tmp/refactor/delete-list.txt").read_text(encoding="utf-8").splitlines()
    if line.strip() and not line.startswith("#")
)
deleted_basenames = {Path(p).name for p in delete}
deleted_stems = {Path(p).stem for p in delete}
SKIP = {".git", ".dsh", ".agents", ".tmp", "obj", "bin", "Output", "artifacts", "node_modules",
        ".vs", "TestResults", ".superpowers", "packages"}
DOC_DIRS = ["docs", "openspec", "src", "tools", "test", "config"]
exts = {".md", ".txt", ".json"}

hits = []
for base in DOC_DIRS:
    d = root / base
    if not d.is_dir():
        continue
    for p in d.rglob("*"):
        if not p.is_file() or p.suffix.lower() not in exts:
            continue
        if any(part in SKIP for part in p.parts):
            continue
        rel = p.relative_to(root).as_posix()
        for i, line in enumerate(p.read_text(encoding="utf-8-sig", errors="replace").splitlines(), 1):
            mentioned = None
            for b in deleted_basenames:
                if b in line:
                    mentioned = b
                    break
            if mentioned is None:
                for s in deleted_stems:
                    if len(s) > 12 and re.search(r"\b" + re.escape(s) + r"\b", line):
                        mentioned = s
                        break
            if mentioned:
                hits.append((rel, i, mentioned, line.strip()[:190]))

print(f"doc lines mentioning deleted files/types: {len(hits)}")
seen = set()
for rel, i, what, text in hits:
    key = (rel, i)
    if key in seen:
        continue
    seen.add(key)
    print(f"{rel}:{i}  [{what}]  {text}")
