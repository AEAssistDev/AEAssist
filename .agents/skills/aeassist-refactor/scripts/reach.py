#!/usr/bin/env python3
"""File-level reachability analysis (lexical, conservative).

Builds a dependency graph between .cs files from the codemap symbol index:
  file A depends on file B when A mentions an identifier that B declares.
Names declared in several files create edges to ALL of them (conservative:
keeps a few extra files rather than proposing a live file for deletion).

Then computes the transitive closure from a set of root files and reports the
files inside --scope that the roots cannot reach. Those are deletion candidates.
The compiler (dotnet build) remains the final oracle.

Usage:
  python reach.py --root <repo> --index <index.json> --scope <prefix,prefix>
      --roots-file <file> --out <report.md> [--json <report.json>]

roots-file: one repo-relative path per line; '# ...' comments allowed.
"""
from __future__ import annotations

import argparse
import json
import os
import re
from collections import Counter, defaultdict

TYPE_KINDS = {"class", "interface", "struct", "record", "enum", "delegate"}
EXCLUDE_DIRS = {
    ".git", ".dsh", ".agents", ".tmp", "obj", "bin", "Output", "artifacts", "packages",
    "node_modules", ".vs", "TestResults",
}
EXCLUDE_FILE_SUFFIX = (".AssemblyAttributes.cs", ".AssemblyInfo.cs", ".g.cs", ".generated.cs")
IDENT_AT = re.compile(r"\b([A-Za-z_][A-Za-z0-9_]*)\b")
WORD = re.compile(r"[A-Za-z_][A-Za-z0-9_]*")


def excluded(rel: str) -> bool:
    parts = rel.replace("\\", "/").split("/")
    if any(p in EXCLUDE_DIRS for p in parts[:-1]):
        return True
    return parts[-1].endswith(EXCLUDE_FILE_SUFFIX)


def strip_comments_and_strings(src: str) -> str:
    out: list[str] = []
    i, n = 0, len(src)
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
        if c == "@" and i + 1 < n and src[i + 1] == '"':
            i += 2
            while i < n:
                if src[i] == '"':
                    if i + 1 < n and src[i + 1] == '"':
                        i += 2
                        continue
                    i += 1
                    break
                i += 1
            out.append(" ")
            continue
        if c == '"' and src[i:i + 3] == '"""':
            j = src.find('"""', i + 3)
            i = n if j == -1 else j + 3
            out.append(" ")
            continue
        if c in ('"', "'"):
            quote = c
            i += 1
            while i < n:
                if src[i] == "\\":
                    i += 2
                    continue
                if src[i] == quote:
                    i += 1
                    break
                i += 1
            out.append(" ")
            continue
        out.append(c)
        i += 1
    return "".join(out)


def iter_files(root: str, exts: set[str] | None):
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames[:] = [d for d in dirnames if d not in EXCLUDE_DIRS]
        for fn in filenames:
            full = os.path.join(dirpath, fn)
            rel = os.path.relpath(full, root).replace("\\", "/")
            if excluded(rel):
                continue
            if exts is None or os.path.splitext(fn)[1].lower() in exts:
                yield rel, full


def read_text(path: str) -> str:
    try:
        with open(path, "r", encoding="utf-8-sig", errors="replace") as f:
            return f.read()
    except OSError:
        return ""


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", required=True)
    ap.add_argument("--index", required=True)
    ap.add_argument("--scope", required=True, help="comma-separated repo-relative path prefixes")
    ap.add_argument("--roots-file", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--json", default="")
    args = ap.parse_args()

    root = os.path.abspath(args.root)
    scopes = [s.strip().replace("\\", "/").rstrip("/") + "/" for s in args.scope.split(",") if s.strip()]

    with open(args.roots_file, "r", encoding="utf-8") as f:
        roots = [ln.strip().replace("\\", "/") for ln in f
                 if ln.strip() and not ln.lstrip().startswith("#")]

    with open(args.index, "r", encoding="utf-8") as f:
        index = json.load(f)
    files = index.get("files", {})

    # name -> declaring files (types only)
    decl_files: dict[str, set[str]] = defaultdict(set)
    file_types: dict[str, list[str]] = defaultdict(list)
    for rel, finfo in files.items():
        rel = rel.replace("\\", "/")
        if not rel.endswith(".cs") or excluded(rel):
            continue
        for sym in finfo.get("s", []):
            if sym.get("k") not in TYPE_KINDS:
                continue
            name = (sym.get("n", "") or "").split("<")[0].strip()
            if not WORD.fullmatch(name or ""):
                continue
            decl_files[name].add(rel)
            file_types[rel].append(name)

    # file -> identifier tokens
    code_files: dict[str, Counter] = {}
    for rel, full in iter_files(root, {".cs"}):
        code_files[rel] = Counter(IDENT_AT.findall(strip_comments_and_strings(read_text(full))))

    # file -> dependency files
    deps: dict[str, set[str]] = defaultdict(set)
    for f, counter in code_files.items():
        for name in counter:
            for d in decl_files.get(name, ()):
                if d != f:
                    deps[f].add(d)

    # reverse: which files reference a given declaring file
    referrers: dict[str, set[str]] = defaultdict(set)
    for f, ds in deps.items():
        for d in ds:
            referrers[d].add(f)

    reachable: set[str] = set()
    stack = list(roots)
    missing_roots = [r for r in roots if r not in code_files]
    while stack:
        cur = stack.pop()
        if cur in reachable:
            continue
        reachable.add(cur)
        for d in deps.get(cur, ()):
            if d not in reachable:
                stack.append(d)

    scoped = sorted(f for f in code_files if any(f.startswith(s) for s in scopes))
    candidates = [f for f in scoped if f not in reachable]

    # group candidates by their directory (relative to scope)
    by_dir: dict[str, list[str]] = defaultdict(list)
    for f in candidates:
        by_dir[os.path.dirname(f)].append(f)
    by_keep_dir: dict[str, list[str]] = defaultdict(list)
    for f in scoped:
        if f in reachable:
            by_keep_dir[os.path.dirname(f)].append(f)

    lines = [
        "# 文件级可达性分析（词法级，保守）",
        "",
        f"- 范围: `{', '.join(s.rstrip('/') for s in scopes)}`",
        f"- 根文件: {len(roots)}（缺失 {len(missing_roots)}）",
        f"- 范围内 .cs 文件: {len(scoped)}",
        f"- 可达（保留候选）: {len(scoped) - len(candidates)}",
        f"- **不可达（删除候选）: {len(candidates)}**",
        "",
        "> 判据：从根文件出发沿「A 提到 B 声明的类型」做传递闭包。同名类型会连到所有声明处，",
        "> 因此闭包偏大（宁可多留）。反射 / 字符串 / 源生成器引用不在图里，删除前须另查；",
        "> 最终以 `dotnet build AEAssist4.sln` 零错误为准。",
        "",
    ]
    if missing_roots:
        lines += ["## 缺失的根文件", ""] + [f"- `{r}`" for r in missing_roots] + [""]
    lines += ["## 不可达文件按目录汇总", "",
              "| 目录 | 删除候选 | 范围内总数 | 保留 |", "|---|---:|---:|---:|"]
    for d in sorted(set(by_dir) | set(by_keep_dir)):
        n_del = len(by_dir.get(d, []))
        n_keep = len(by_keep_dir.get(d, []))
        if n_del:
            lines.append(f"| `{d}` | {n_del} | {n_del + n_keep} | {n_keep} |")
    lines += ["", "## 删除候选（全部）", ""]
    for f in candidates:
        external = sorted(r for r in referrers.get(f, ()) if not any(r.startswith(s) for s in scopes))
        flag = ("  ← 范围外引用: " + ", ".join(external[:5])) if external else ""
        lines.append(f"- `{f}`{flag}")
    lines += ["", "## 可达文件（保留）", ""]
    for f in sorted(f for f in scoped if f in reachable):
        lines.append(f"- `{f}`")

    os.makedirs(os.path.dirname(os.path.abspath(args.out)) or ".", exist_ok=True)
    with open(args.out, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    if args.json:
        with open(args.json, "w", encoding="utf-8") as f:
            json.dump({"roots": roots, "scoped": scoped, "reachable": sorted(reachable & set(scoped)),
                       "candidates": candidates, "missing_roots": missing_roots,
                       "deps": {k: sorted(v) for k, v in deps.items()}},
                      f, ensure_ascii=False, indent=1)

    print(f"[reach] scoped={len(scoped)} reachable={len(scoped) - len(candidates)} "
          f"candidates={len(candidates)} missing_roots={len(missing_roots)}")
    print(f"[reach] report -> {args.out}")
    for d in sorted(by_dir, key=lambda x: -len(by_dir[x]))[:25]:
        print(f"  {len(by_dir[d]):>4}  {d}")


if __name__ == "__main__":
    main()
