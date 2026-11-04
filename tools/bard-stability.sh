#!/usr/bin/env bash
# P2.3 排序稳定率：同一批同父候选，按不同的教师段长与预算各排一次序。
#
# 存在理由：`eval siblings` 发现 60 秒视界上 oracle 证不了最优，于是"教师值"只是
# 一个被剪断的现职解。拿这种数当参照之前，必须先量清楚它有多不稳——这就是本脚本。
#
# 判据不是"稳定率必须高"，而是**噪声是否小于信号**：
#   noise  = 6 个配置赢家值的极差（只改"搜索怎么被切"，同一个决策点）
#   signal = 基准配置里第一名与第二名的差
# noise/signal > 1 时，这个局面上的"谁排第一"整个落在测量误差里，
# 它就不能用来给模型评分——该换局面，不是换模型。
set -euo pipefail

cd "$(dirname "$0")/.."

OUT="${1:-artifacts/tmp/p23-stability.txt}"
DLL="Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll"

echo "building the trainer..."
dotnet build tools/AEAssist4.BardAI.Trainer/AEAssist4.BardAI.Trainer.csproj \
  -c Debug -p:Platform=x64 >/dev/null

echo "running eval stability (3 fixtures x 6 configs x 26 candidates)..."
dotnet "$DLL" eval stability > "$OUT" 2>&1
echo "exit=$?" >> "$OUT"

# 汇总结论：每个夹具一行 verdict。
echo
grep -E "^(stability|  rate|  noise|  signal|  verdict)" "$OUT" || true
echo
echo "full log: $OUT"
