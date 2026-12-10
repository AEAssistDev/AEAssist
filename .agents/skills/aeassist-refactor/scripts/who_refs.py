import json

with open(".tmp/refactor/trainer-reach.json", encoding="utf-8") as f:
    d = json.load(f)
deps = d["deps"]
reachable = set(d["reachable"])
cand = set(d["candidates"])

# who (among reachable) references each file
parents = {}
for src, dsts in deps.items():
    for dst in dsts:
        parents.setdefault(dst, set()).add(src)

watch = [p for p in d["scoped"] if any(k in p for k in (
    "/Pi0/", "/StateInjection/", "/Oracle/", "/LearnedCeiling/", "/Learned/",
    "/Policy/", "/RRead/", "/Diagnostics/", "GenomeLoader", "AoeDamageFilter",
    "PolicyRotationHost", "SingleTargetScope", "G2CoordinateSearch", "DirectiveDagger",
))]
for p in sorted(watch):
    tag = "CAND" if p in cand else "KEEP"
    rs = sorted(r for r in parents.get(p, ()) if r in reachable)
    print(f"{tag}  {p}")
    for r in rs[:8]:
        print(f"        <- {r}")
