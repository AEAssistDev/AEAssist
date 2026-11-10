import json
import sys

for tag in ("acr", "trainer"):
    with open(f".tmp/refactor/{tag}-report.json", encoding="utf-8") as f:
        d = json.load(f)
    print("==", tag, "==")
    decl = [r for r in d["decls"] if r["code_total"] <= 1]
    print("decl-only types (code_total<=1):", len(decl))
    for r in decl:
        print(f"  {r['name']:<42} total={r['code_total']}  {r['file']}:{r['line']}")
    dead = [r for r in d["decls"] if r["class"].startswith("DEAD")]
    print("DEAD(external=0) but self-referenced in own file:", len(dead) - len(decl))
    print()
