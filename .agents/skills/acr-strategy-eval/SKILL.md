---
name: acr-strategy-eval
description: 评估或迭代 AEAssist4 任一纯优先级 ACR（mch/pct/war/whm/bard）的实战策略表现时使用——遵循跨职业优化手册，运行多轴多种子自动化跑分与对比防退化门禁。
---

# 多职业 ACR 纯优先级策略评估与迭代

适用于 `MachinistAI`、`PictomancerAI`、`WarriorAI`、`WhiteMageAI` 与 `BardAI` 的策略审计、消融实验与发布前回归验证。

方法论与通用优化杠杆详见 [`acr/docs/ai-acr/strategy-optimization-playbook.md`](../../../acr/docs/ai-acr/strategy-optimization-playbook.md)。

## 自动化评估命令

**① 采集基线 / 对比候选版本（`--job` 取 `mch|pct|war|whm|bard`）**

```powershell
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-acr `
  --job <job> `
  --acr-dir Output/Release/ACR `
  --schedules-dir test/AEAssist4.Simulation/Schedules `
  --seeds 1,2,3 `
  --tag <label> `
  --json artifacts/acr-eval/<job>-<label>.json `
  --markdown artifacts/acr-eval/<job>-<label>.md `
  --compare artifacts/acr-eval/<job>-baseline.json `
  --fail-below-baseline
```

- 诗人另可通过 `eval-bard` 额外载入 `artifacts/fflogs/` Top-20 实机数据做横向对照。
- 评估默认覆盖 6 个典型多机制场景：`free-390`（木桩反应式）、`lindwurm`（timeline）、`m1s`（timeline）、`m2s`（双目标 timeline）、`m3s`（timeline）与 `aoe-3target`（三目标群攻），输出个人预期伤害、团辅贡献、总贡献、`rPPS`、团辅窗占比、各职业核心爆发命中率与溢出/浪费计数。

**② 全量测试与零分配门禁**

```powershell
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll verify-acr --duration-sec=30
dotnet acr/test/AEAssist4.CombatRoutine.Benchmarks/bin/x64/Release/AEAssist4.CombatRoutine.Benchmarks.dll --output artifacts/CombatRoutineBenchmarks
```

> 运行 `Benchmarks` 时使用默认 `10,000` 帧预热 / `100,000` 帧测量，避免手工缩小样本导致冷启动极小常量分配除以小帧数误触 `+20%` 基线门禁。
