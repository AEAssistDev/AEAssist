#!/usr/bin/env bash
# P0.2：把 `BardTuning` 的每一维各乘 0.5 / 2.0，看生产动作序列变不变。
#
# 用法（在仓库根）：
#   bash tools/bard-tuning-perturbation.sh [输出目录] [场景] [episode 毫秒]
#   默认 artifacts/tmp/p02  m1s  540000
#
# 判据：每一维产出"改前/改后"一行；`objective` 与动作序列签名**都相同**就标 `inert`。
# 这个脚本存在的理由见 `docs/plans/2026-11-04-bard-training-loop-rebuild.md` §二之二：
# 它一次性证明了 10 维全部 inert，把"改了没反应"从猜测变成读数。
#
# 注意：`--weights` 只认 10 维基因组（`GenomeLoader.LoadWeights` 要求 `w` 数组且长度等于
# `BardTuning.Count`）；给 `plan-model.bundle.json` 会被明确拒绝，不会静默退回先验。
set -u
cd "$(dirname "$0")/.." || exit 1

OUT="${1:-artifacts/tmp/p02}"
SCHEDULE="${2:-m1s}"
EPISODE_MS="${3:-540000}"
TRAINER="Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll"
BASE="$OUT/prior.json"

mkdir -p "$OUT"
cat > "$BASE" <<'JSON'
{"version":1,"metadata":"prior","w":[2.0,8000.0,1.216,5000.0,200.0,250.0,0.04,35.0,140.0,4.0]}
JSON

# 一维的镜像：跑一轮 trace，回 `tag|objective|序列签名|动作条数`。
run_one() {
  local tag="$1" weights="$2"
  dotnet "$TRAINER" trace --weights="$weights" --schedule="$SCHEDULE" --episode-ms="$EPISODE_MS" \
    > "$OUT/$tag.txt" 2>&1
  local obj
  obj=$(grep -m1 '^objective=' "$OUT/$tag.txt" | sed 's/objective=\([0-9]*\).*/\1/')
  local sig
  sig=$(awk '/^-- submissions --$/{f=1;next} f' "$OUT/$tag.txt" | tr -s ' ' | md5sum | cut -c1-12)
  local acts
  acts=$(awk '/^-- submissions --$/{f=1;next} f' "$OUT/$tag.txt" | wc -l)
  echo "$tag|$obj|$sig|$acts"
}

# 先把 20 份扰动基因组写出来，再逐份跑——这样中途 Ctrl-C 也能重跑剩下的。
python - "$BASE" "$OUT" <<'PY'
import json, os, sys
base = json.load(open(sys.argv[1], encoding="utf-8"))
outdir = sys.argv[2]
dims = ["PartyBuffWeight", "DotRefreshWindowMs", "DotRefreshRatio", "ApexHoldForWindowMs",
        "PitchPerfectSlackMs", "WindowGateLeadMs", "WindowDeadZone", "SoulVoiceOverflowPrice",
        "RepertoireOverflowPrice", "OgcdSetBranches"]
for index, dim in enumerate(dims):
    for multiplier, tag in ((0.5, "half"), (2.0, "twice")):
        weights = list(base["w"])
        weights[index] = weights[index] * multiplier
        path = os.path.join(outdir, f"{index:02d}-{dim}-{tag}.json")
        json.dump({"version": 1, "metadata": f"{dim}x{multiplier}", "w": weights},
                  open(path, "w", encoding="utf-8"))
PY

: > "$OUT/summary.txt"
run_one base "$BASE" | tee -a "$OUT/summary.txt"
for genome in "$OUT"/[0-9][0-9]-*.json; do
  run_one "$(basename "$genome" .json)" "$genome" >> "$OUT/summary.txt"
done

# 判定：与 base 行比较 objective 与签名都相同就是 inert。
python - "$OUT/summary.txt" <<'PY'
import sys
rows = [line.strip().split("|") for line in open(sys.argv[1], encoding="utf-8") if line.strip()]
head, rest = rows[0], rows[1:]
print(f"{'dimension':38} {'objective':>10}  {'signature':12} {'actions':>7}  verdict")
print(f"{'base':38} {head[1]:>10}  {head[2]:12} {head[3]:>7}")
inert = 0
for tag, obj, sig, acts in rest:
    same = obj == head[1] and sig == head[2]
    inert += same
    verdict = "inert" if same else "LIVE"
    print(f"{tag:38} {obj:>10}  {sig:12} {acts:>7}  {verdict}")
print(f"\n{inert}/{len(rest)} perturbations produced an identical action sequence.")
PY
