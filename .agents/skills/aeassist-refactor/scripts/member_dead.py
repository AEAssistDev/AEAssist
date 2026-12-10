#!/usr/bin/env python3
"""Member-level dead-code candidates (lexical, conservative).

For every method/field/property/enumMember declared inside --scope, count
identifier occurrences across all .cs files (comments and strings stripped).
Report members with no reference outside their declaration file. Members of
public types are still reported but flagged, since they may be ABI/reflection.

Usage: python member_dead.py --root <repo> --index <index.json>
       --scope <prefix> --out <report.md>
"""
from __future__ import annotations

import argparse
import json
import os
import re
from collections import Counter, defaultdict

MEMBER_KINDS = {"method", "field", "property", "enumMember"}
TYPE_KINDS = {"class", "interface", "struct", "record", "enum", "delegate"}
EXCLUDE_DIRS = {
    ".git", ".dsh", ".agents", ".tmp", "obj", "bin", "Output", "artifacts", "packages",
    "node_modules", ".vs", "TestResults",
}
EXCLUDE_FILE_SUFFIX = (".AssemblyAttributes.cs", ".AssemblyInfo.cs", ".g.cs", ".generated.cs")
IDENT_AT = re.compile(r"\b([A-Za-z_][A-Za-z0-9_]*)\b")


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


def iter_files(root: str):
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames[:] = [d for d in dirnames if d not in EXCLUDE_DIRS]
        for fn in filenames:
            full = os.path.join(dirpath, fn)
            rel = os.path.relpath(full, root).replace("\\", "/")
            if excluded(rel) or not fn.lower().endswith(".cs"):
                continue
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
    ap.add_argument("--scope", required=True)
    ap.add_argument("--out", required=True)
    args = ap.parse_args()

    root = os.path.abspath(args.root)
    scope = args.scope.strip().replace("\\", "/").rstrip("/") + "/"

    with open(args.index, "r", encoding="utf-8") as f:
        files = json.load(f).get("files", {})

    members: list[dict] = []
    type_sig: dict[str, str] = {}
    for rel, finfo in files.items():
        rel = rel.replace("\\", "/")
        if not rel.endswith(".cs") or excluded(rel):
            continue
        for sym in finfo.get("s", []):
            if sym.get("k") in TYPE_KINDS:
                type_sig[rel + "::" + (sym.get("n") or "")] = sym.get("sig", "")
        if not rel.startswith(scope):
            continue
        for sym in finfo.get("s", []):
            if sym.get("k") not in MEMBER_KINDS:
                continue
            name = (sym.get("n") or "").split("<")[0].split("(")[0].strip()
            if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", name or ""):
                continue
            members.append({"file": rel, "line": sym.get("s"), "kind": sym["k"],
                            "name": name, "sig": sym.get("sig", ""),
                            "q": sym.get("q", "")})

    tokens_by_file: dict[str, Counter] = {}
    for rel, full in iter_files(root):
        tokens_by_file[rel] = Counter(IDENT_AT.findall(strip_comments_and_strings(read_text(full))))

    # name -> total references in all files (excluding declaration file counted separately)
    totals: Counter = Counter()
    for rel, counter in tokens_by_file.items():
        totals.update(counter)

    dead, self_only, external = [], [], []
    for m in members:
        name = m["name"]
        own = tokens_by_file.get(m["file"], Counter()).get(name, 0)
        total = totals.get(name, 0)
        # declaration itself contributes ~1 occurrence in its own file
        outside = total - own
        m["own"] = own
        m["outside"] = outside
        if outside <= 0 and own <= 1:
            dead.append(m)
        elif outside <= 0:
            self_only.append(m)
        else:
            external.append(m)

    def key(m):
        return (m["file"], m["line"] or 0)

    lines = [
        "# 成员级死代码候选（词法级，保守）",
        "",
        f"- 范围: `{scope.rstrip('/')}`",
        f"- 成员总数: {len(members)}；**全仓仅声明一次（真死代码候选）: {len(dead)}**；仅文件内使用: {len(self_only)}；有外部引用: {len(external)}",
        "",
        "> `own` = 声明文件内该标识符出现次数（含声明本身），`outside` = 全仓其他文件出现次数。",
        "> 接口实现 / 反射 / 字符串 / 源生成器引用不在统计内；`public` 成员可能是对外 ABI。",
        "> 最终以 `dotnet build AEAssist4.sln` 零错误为准，删前逐条核实。",
        "",
        "## 无任何外部引用（按文件分组）",
        "",
    ]
    grouped: dict[str, list[dict]] = defaultdict(list)
    for m in sorted(dead, key=key):
        grouped[m["file"]].append(m)
    for f in sorted(grouped):
        lines.append(f"### `{f}`")
        lines.append("")
        for m in grouped[f]:
            vis = "public" if "public " in m["sig"] else ("internal" if "internal " in m["sig"] else "private/protected")
            lines.append(f"- :{m['line']} [{m['kind']}/{vis}] `{m['name']}`  own={m['own']} — `{m['sig'][:150]}`")
        lines.append("")

    os.makedirs(os.path.dirname(os.path.abspath(args.out)) or ".", exist_ok=True)
    with open(args.out, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    print(f"[member_dead] members={len(members)} dead={len(dead)} self_only={len(self_only)} -> {args.out}")
    for f in sorted(grouped, key=lambda x: -len(grouped[x]))[:20]:
        print(f"  {len(grouped[f]):>3}  {f}")


if __name__ == "__main__":
    main()
