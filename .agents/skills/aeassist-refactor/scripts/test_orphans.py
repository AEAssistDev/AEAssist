#!/usr/bin/env python3
"""Find dead helper files in test projects.

In test projects every file containing [Fact]/[Theory]/[MemberData]/[Collection]
is a reflection root. Unreachable = helper/fixture files with no facts AND not
referenced by any other test file (nor by production code).
"""
from __future__ import annotations
import argparse, json, os, re
from collections import defaultdict

EXCLUDE_DIRS = {".git", ".dsh", ".agents", ".tmp", "obj", "bin", "Output", "artifacts",
                "packages", "node_modules", ".vs", "TestResults", ".superpowers"}
IDENT = re.compile(r"\b([A-Za-z_][A-Za-z0-9_]*)\b")
TYPE_KINDS = {"class", "interface", "struct", "record", "enum", "delegate"}
FACT = re.compile(r"\[(?:Fact|Theory|MemberData|ClassData|Collection|CollectionDefinition|AssemblyFixture)\b")


def strip_cs(src):
    out, i, n = [], 0, len(src)
    while i < n:
        c = src[i]
        if c == "/" and i+1 < n and src[i+1] == "/":
            j = src.find("\n", i)
            if j == -1: break
            out.append("\n"); i = j+1; continue
        if c == "/" and i+1 < n and src[i+1] == "*":
            j = src.find("*/", i+2); end = n if j == -1 else j+2
            out.append("\n" * src.count("\n", i, end)); i = end; continue
        if c in ('"', "'") or (c == "@" and i+1 < n and src[i+1] == '"'):
            if c == "@": i += 1
            q = src[i]; i += 1
            while i < n:
                if src[i] == "\\": i += 2; continue
                if src[i] == q:
                    if q == '"' and i+1 < n and src[i+1] == '"': i += 2; continue
                    i += 1; break
                i += 1
            out.append(" "); continue
        out.append(c); i += 1
    return "".join(out)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", required=True)
    ap.add_argument("--index", required=True)
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    root = os.path.abspath(a.root)
    with open(a.index, encoding="utf-8") as f:
        index = {k.replace("\\", "/"): v for k, v in json.load(f).get("files", {}).items()}

    allcs = []
    for d, dn, fn in os.walk(root):
        dn[:] = [x for x in dn if x not in EXCLUDE_DIRS]
        for f in fn:
            if f.lower().endswith(".cs"):
                allcs.append(os.path.relpath(os.path.join(d, f), root).replace("\\", "/"))
    raw = {r: open(os.path.join(root, r), encoding="utf-8-sig", errors="replace").read() for r in allcs}
    code = {r: strip_cs(s) for r, s in raw.items()}

    declared = defaultdict(set)
    for r, info in index.items():
        if not r.endswith(".cs"): continue
        for s in info.get("s", []):
            if s.get("k") in TYPE_KINDS:
                n = str(s.get("n") or "").split("<")[0].split("(")[0].strip()
                if re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", n):
                    declared[n].add(r)
    edges = defaultdict(set)
    for r, c in code.items():
        for name in set(IDENT.findall(c)):
            for decl in declared.get(name, ()):
                if decl != r:
                    edges[r].add(decl)

    test_projects = sorted(
        {"/".join(r.split("/")[:2]) for r in allcs if r.startswith("test/") and len(r.split("/")) >= 3}
        | {"/".join(r.split("/")[:3]) for r in allcs if r.startswith("acr/test/") and len(r.split("/")) >= 4}
    )
    lines = ["# 测试工程死辅助文件", "",
             "> 根 = 所有含 [Fact]/[Theory]/... 的文件（xUnit 反射发现）+ 被生产代码引用的文件。",
             "> 不可达 = 无断言特性、且不被任何其他 .cs 引用的 helper/fixture 文件。", ""]
    total = 0
    for proj in test_projects:
        pfx = proj + "/"
        inproj = {r for r in allcs if r.startswith(pfx)}
        roots = {r for r in inproj if FACT.search(raw.get(r, ""))}
        # any file referenced from outside the project is also a root
        outside_tokens = defaultdict(set)
        for outside, c in code.items():
            if outside.startswith(pfx): continue
            for t in IDENT.findall(c):
                outside_tokens[t].add(outside)
        for r in inproj:
            for t, decls in declared.items():
                if r in decls and outside_tokens.get(t):
                    roots.add(r)
                    break
        seen = set(roots); stack = list(roots)
        while stack:
            cur = stack.pop()
            for nxt in edges.get(cur, ()):
                if nxt in inproj and nxt not in seen:
                    seen.add(nxt); stack.append(nxt)
        orphan = sorted(inproj - seen)
        total += len(orphan)
        lines.append(f"## `{proj}` — 文件 {len(inproj)}，根 {len(roots)}，不可达 **{len(orphan)}**")
        lines.append("")
        for r in orphan:
            lines.append(f"- `{r}`")
        lines.append("")
    lines.insert(3, f"- 合计候选: **{total}**")
    lines.insert(4, "")
    with open(a.out, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    print("test orphan candidates:", total, "->", a.out)


if __name__ == "__main__":
    main()
