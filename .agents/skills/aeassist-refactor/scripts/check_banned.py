"""Independent scan of the banned-word list in the term glossary (28 entries) over the live scan surface.
The list is the one in docs/conventions/comments-and-i18n.md; nothing else enforces it.
Reports NEW hits only (i.e. lines not present verbatim in HEAD), so pre-existing
intentional mentions in the rules docs don't create noise.
"""
from __future__ import annotations

import os
import re
import subprocess

ROOT = os.getcwd()
BANNED = [
    ("在飞", None), ("漂移", None), ("账本", None), ("台账", None),
    ("车道", None), ("纪元", None), ("世代", None),
    ("冻结目标", None), ("快捷键", None), ("木人", None), ("剑客", None),
    ("疾跑", None), ("抓取", None), ("写盘", None), ("时间线", None),
    ("起手循环", None), ("ForcedQueue", None),
    ("回中", r"回中(?!文)"),
    ("追星箭", None), ("旅神", None), ("风咬", None),
    ("毒咬", r"(?<!烈)毒咬"), ("侧风箭", None), ("广域群射", None),
    ("神速歌", None), ("灵声", None), ("灵泉", None), ("贤人", None),
]
EXCLUDED_PATHS = [
    "docs/conventions/comments-and-i18n.md",
    "docs/ffxiv-cn-terminology-sources.md",
    "AGENTS.md",
    ".agents/skills/aeassist-refactor/SKILL.md",
    ".agents/skills/aeassist-refactor/scripts/check_banned.py",
]
EXCLUDED_SEGMENTS = ["/obj/", "/bin/", "/.superpowers/", "/artifacts/", "/Output/", "/.tmp/", "/.git/"]
SCAN_DIRS = ["docs", "src", "test", "tools", "openspec", ".github", "acr", ".agents", "templates"]
SCAN_EXT = {".md", ".cs", ".json", ".yml", ".yaml", ".props", ".editorconfig"}
ROOT_FILES = ["AGENTS.md", "README.md", "Directory.Build.props", ".editorconfig"]


def rel(p: str) -> str:
    return os.path.relpath(p, ROOT).replace("\\", "/")


def excluded(r: str) -> bool:
    if any(r.startswith(e) or f"/{e}" in r for e in EXCLUDED_PATHS):
        return True
    return any(seg in f"/{r}" for seg in EXCLUDED_SEGMENTS)


candidates: list[str] = []
for d in SCAN_DIRS:
    for dp, dn, fns in os.walk(os.path.join(ROOT, d)):
        dn[:] = [x for x in dn if x not in {"obj", "bin", ".superpowers", "artifacts", "Output", ".tmp"}]
        for fn in fns:
            if os.path.splitext(fn)[1].lower() in SCAN_EXT:
                candidates.append(os.path.join(dp, fn))
for f in ROOT_FILES:
    p = os.path.join(ROOT, f)
    if os.path.exists(p):
        candidates.append(p)


def head_text(path: str) -> str | None:
    r = subprocess.run(["git", "show", f"HEAD:{rel(path)}"], capture_output=True)
    if r.returncode != 0:
        return None
    return r.stdout.decode("utf-8", errors="replace")


new_hits: list[str] = []
for path in candidates:
    r = rel(path)
    if excluded(r) or not os.path.isfile(path):
        continue
    text = open(path, encoding="utf-8", errors="replace").read()
    htext = head_text(path) or ""
    hlines = set(htext.splitlines())
    for i, line in enumerate(text.splitlines(), 1):
        if line in hlines:
            continue  # unchanged line -> pre-existing, not newly introduced
        for word, pattern in BANNED:
            if re.search(pattern or re.escape(word), line):
                new_hits.append(f"{r}:{i}: 「{word}」 {line.strip()[:120]}")
                break

print(f"scan surface: {len(candidates)} files; NEW banned-word hits: {len(new_hits)}")
for h in new_hits[:60]:
    print("  ! " + h)
