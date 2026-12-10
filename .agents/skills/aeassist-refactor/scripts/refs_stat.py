#!/usr/bin/env python3
"""Lexical reference statistics for a C# project (dead-code candidate finder).

Reads the codemap symbol index for *declarations* and scans the whole repository
for *occurrences* of each declared type name, then ranks types/files by how few
references they have. This is a CANDIDATE generator, not an oracle:
  - the compiler (dotnet build) is the ground truth for compiled references;
  - reflection / DI / source-generator / CLI-string references are grepped
    separately before a deletion (see the skill's verification checklist).

Usage:
  python refs_stat.py --root <repo> --index <index.json> --roots <prefix,prefix> \
      --out <report.md> [--json <report.json>] [--top 100]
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
WORD = re.compile(r"[A-Za-z_][A-Za-z0-9_]*")
IDENT_AT = re.compile(r"\b([A-Za-z_][A-Za-z0-9_]*)\b")


def excluded(rel: str) -> bool:
    parts = rel.replace("\\", "/").split("/")
    if any(p in EXCLUDE_DIRS for p in parts[:-1]):
        return True
    return parts[-1].endswith(EXCLUDE_FILE_SUFFIX)


def strip_comments_and_strings(src: str) -> str:
    """Blank out C# comments and string/char contents, keep identifiers & newlines."""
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
        if c == '"':
            i += 1
            while i < n:
                if src[i] == "\\":
                    i += 2
                    continue
                if src[i] == '"':
                    i += 1
                    break
                i += 1
            out.append(" ")
            continue
        if c == "'":
            i += 1
            while i < n:
                if src[i] == "\\":
                    i += 2
                    continue
                if src[i] == "'":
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
    ap.add_argument("--roots", required=True, help="comma-separated path prefixes of target projects")
    ap.add_argument("--out", required=True)
    ap.add_argument("--json", default="")
    ap.add_argument("--top", type=int, default=120)
    args = ap.parse_args()

    root = os.path.abspath(args.root)
    roots = [r.strip().replace("\\", "/").rstrip("/") + "/" for r in args.roots.split(",") if r.strip()]

    with open(args.index, "r", encoding="utf-8") as f:
        index = json.load(f)
    files = index.get("files", {})

    # ---- declarations: types defined in the target projects ----
    decls: list[dict] = []
    kinds: Counter = Counter()
    for rel, finfo in files.items():
        if not rel.endswith(".cs") or excluded(rel):
            continue
        if not any(rel.startswith(r) for r in roots):
            continue
        for sym in finfo.get("s", []):
            kinds[sym.get("k", "?")] += 1
            if sym.get("k") not in TYPE_KINDS:
                continue
            name = sym.get("n", "")
            name = name.split("<")[0].strip()
            if not WORD.fullmatch(name or ""):
                continue
            decls.append({"name": name, "file": rel, "line": sym.get("s", 0),
                          "kind": sym.get("k"), "qualified": sym.get("q", name)})

    # de-duplicate (nested type with same name in one file)
    seen = set()
    uniq = []
    for d in decls:
        key = (d["name"], d["file"])
        if key not in seen:
            seen.add(key)
            uniq.append(d)
    decls = uniq

    # ---- code corpus: identifier counts per file, comments/strings blanked ----
    code_counts: dict[str, Counter] = defaultdict(Counter)  # name -> file -> count
    corpus_files: list[str] = []
    for rel, full in iter_files(root, {".cs"}):
        txt = strip_comments_and_strings(read_text(full))
        c = Counter(IDENT_AT.findall(txt))
        for name, cnt in c.items():
            code_counts[name][rel] += cnt
        corpus_files.append(rel)

    # ---- text corpus: any textual mention (docs, json, cs) for reflection awareness ----
    text_files: dict[str, Counter] = defaultdict(Counter)  # name -> file -> count
    for rel, full in iter_files(root, None):
        txt = read_text(full)
        c = Counter(IDENT_AT.findall(txt))
        for name, cnt in c.items():
            text_files[name][rel] += cnt

    target_files = sorted({d["file"] for d in decls})
    target_set = set(target_files)

    results = []
    for d in decls:
        name = d["name"]
        by_file = code_counts.get(name, Counter())
        total = sum(by_file.values())
        self_cnt = by_file.get(d["file"], 0)
        external = total - self_cnt
        ext_files = {f: n for f, n in by_file.items() if f != d["file"]}
        outside_target = {f: n for f, n in ext_files.items() if f not in target_set}
        text_mentions = sum(text_files.get(name, Counter()).values())
        text_mention_files = [f for f in text_files.get(name, Counter()) if f not in target_set]
        if external == 0:
            cls = "DEAD(0 code refs)"
        elif not outside_target:
            cls = "ISLAND(only target-internal refs)"
        else:
            cls = "LIVE"
        results.append({
            **d,
            "code_total": total, "self": self_cnt, "external": external,
            "ext_files": sorted(ext_files, key=lambda f: -ext_files[f]),
            "outside_target_files": sorted(outside_target, key=lambda f: -outside_target[f]),
            "text_mentions": text_mentions,
            "text_mention_files": text_mention_files[:12],
            "class": cls,
        })

    results.sort(key=lambda r: (r["external"], r["code_total"], r["file"]))

    # ---- file-level rollup ----
    per_file: dict[str, list] = defaultdict(list)
    for r in results:
        per_file[r["file"]].append(r)
    file_rows = []
    for f in target_files:
        rs = per_file[f]
        alive = [r for r in rs if r["class"] == "LIVE"]
        islands = [r for r in rs if r["class"] == "ISLAND(only target-internal refs)"]
        dead = [r for r in rs if r["class"] == "DEAD(0 code refs)"]
        file_rows.append({"file": f, "types": len(rs), "live": len(alive),
                          "island": len(islands), "dead": len(dead)})
    file_rows.sort(key=lambda r: (r["live"], -r["dead"], r["file"]))

    # ---- render ----
    head = [
        "# 引用统计报告（词法级，候选生成器）",
        "",
        f"- 目标前缀: `{', '.join(r.rstrip('/') for r in roots)}`",
        f"- 目标工程内声明类型: {len(decls)}（文件 {len(target_files)}）",
        f"- 全仓扫描 .cs 文件: {len(corpus_files)}；文本语料文件: 见 text_mentions",
        f"- 符号种类直方图: {dict(kinds.most_common())}",
        "",
        "> 判据：`DEAD` = 除自身声明处外零代码引用；`ISLAND` = 只被目标工程内部引用；",
        "> `LIVE` = 有目标工程外的代码引用。词法统计会高估同名标识符、低估反射/特性/源生成器引用；",
        "> **最终以 `dotnet build AEAssist4.sln` 零错误为准**，删除前另查字符串字面量与文档引用。",
        "",
        "## 分类计数",
        "",
    ]
    cc = Counter(r["class"] for r in results)
    for k, v in cc.items():
        head.append(f"- {k}: {v}")
    head += ["", "## 零引用 / 低引用类型（按外部代码引用升序）", "",
             "| 类型 | 文件 | 外部引用 | 分类 | 工程外引用文件 |", "|---|---|---:|---|---|"]
    for r in results[: args.top]:
        ext = ", ".join(r["outside_target_files"][:4]) or "—"
        head.append(f"| `{r['name']}` | `{r['file']}:{r['line']}` | {r['external']} | "
                    f"{r['class']} | {ext} |")

    head += ["", "## 文件级：整文件无工程外引用的候选", "",
             "| 文件 | 类型数 | LIVE | ISLAND | DEAD |", "|---|---:|---:|---:|---:|"]
    for r in file_rows:
        if r["live"] == 0:
            head.append(f"| `{r['file']}` | {r['types']} | {r['live']} | {r['island']} | {r['dead']} |")

    os.makedirs(os.path.dirname(os.path.abspath(args.out)) or ".", exist_ok=True)
    with open(args.out, "w", encoding="utf-8") as f:
        f.write("\n".join(head) + "\n")
    if args.json:
        with open(args.json, "w", encoding="utf-8") as f:
            json.dump({"decls": results, "files": file_rows,
                       "kinds": dict(kinds)}, f, ensure_ascii=False, indent=1)

    print(f"[refs_stat] {len(decls)} types in {len(target_files)} files; "
          f"DEAD={cc['DEAD(0 code refs)']} ISLAND={cc['ISLAND(only target-internal refs)']} "
          f"LIVE={cc['LIVE']}")
    print(f"[refs_stat] report -> {args.out}")
    print("[refs_stat] kinds:", dict(kinds.most_common()))
    print("[refs_stat] top-30 least-referenced:")
    for r in results[:30]:
        print(f"  {r['external']:>4}  {r['class']:<34} {r['name']:<40} {r['file']}")


if __name__ == "__main__":
    main()
