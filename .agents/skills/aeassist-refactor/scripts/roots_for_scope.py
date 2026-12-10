#!/usr/bin/env python3
"""Compute reachability roots for a project: files in --scope that are
referenced from outside --scope, plus explicit --extra roots.

Rationale: a library/CLI project has no single Main. Its live surface is
whatever other projects (or the host, via reflection) point at. We take the
conservative union of (a) every scoped file declaring a type mentioned by
any .cs outside the scope and (b) an explicit extra-roots file for reflection
entry points (IRoutinePackage, [Service]/[Module], IDalamudPlugin, ...).

Usage: python roots_for_scope.py --root <repo> --index <index.json>
       --scope <prefix> --out <roots.txt> [--extra <roots.txt>]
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
    ap.add_argument("--extra", default="")
    args = ap.parse_args()

    root = os.path.abspath(args.root)
    scope = args.scope.strip().replace("\\", "/").rstrip("/") + "/"

    with open(args.index, "r", encoding="utf-8") as f:
        files = json.load(f).get("files", {})

    decl_files: dict[str, set[str]] = defaultdict(set)
    for rel, finfo in files.items():
        rel = rel.replace("\\", "/")
        if not rel.endswith(".cs") or excluded(rel):
            continue
        for sym in finfo.get("s", []):
            if sym.get("k") not in TYPE_KINDS:
                continue
            name = (sym.get("n", "") or "").split("<")[0].strip()
            if WORD.fullmatch(name or ""):
                decl_files[name].add(rel)

    outside_tokens: Counter = Counter()
    inside_tokens: Counter = Counter()
    scoped_files: set[str] = set()
    for rel, full in iter_files(root):
        tokens = Counter(IDENT_AT.findall(strip_comments_and_strings(read_text(full))))
        if rel.startswith(scope):
            scoped_files.add(rel)
            inside_tokens.update(tokens)
        else:
            outside_tokens.update(tokens)

    # any type declared in scope that is mentioned outside scope
    roots = {d for name, ds in decl_files.items()
             if outside_tokens.get(name, 0) > 0 and any(d.startswith(scope) for d in ds)
             for d in ds if d.startswith(scope)}
    # also: any scoped file that is itself mentioned by name outside (reflection-ish)
    for rel in scoped_files:
        if outside_tokens.get(os.path.splitext(os.path.basename(rel))[0], 0) > 0:
            roots.add(rel)

    if args.extra:
        with open(args.extra, "r", encoding="utf-8") as f:
            for ln in f:
                ln = ln.strip().replace("\\", "/")
                if ln and not ln.startswith("#"):
                    roots.add(ln)

    roots = sorted(roots)
    os.makedirs(os.path.dirname(os.path.abspath(args.out)) or ".", exist_ok=True)
    with open(args.out, "w", encoding="utf-8", newline="\n") as f:
        f.write("# auto-generated roots (external references + explicit)\n")
        for r in roots:
            f.write(r + "\n")
    print(f"[roots] scoped={len(scoped_files)} roots={len(roots)} -> {args.out}")
    for r in roots[:40]:
        print("  " + r)


if __name__ == "__main__":
    main()
