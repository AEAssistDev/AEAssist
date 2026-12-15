---
name: acr-strategy-eval
description: 评估或迭代纯优先级 ACR（23 职业）或跨职业 6 场景 `eval-acr` 实战策略表现时使用（诗人深度验收另见 bard-eval）——遵循跨职业优化手册，运行多轴多种子自动化跑分与对比防退化门禁。
---

# 多职业 ACR 纯优先级策略评估与迭代

适用于全 23 职业 ACR 及跨职业 6 场景横向评估与策略优化（诗人专项五原则与 15 场景深度验收使用 [`bard-eval`](../bard-eval/SKILL.md)）。

方法论与通用优化杠杆详见 [`acr/docs/ai-acr/strategy-optimization-playbook.md`](../../../acr/docs/ai-acr/strategy-optimization-playbook.md)。

## 自动化评估命令

**① 构建（若改动了宿主或 `Simulation`，先构建 `AEAssist4.sln`）**

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64   # 仅改动 acr/ 时可跳过
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
```

**② 首次采集基线（`--job` 支持全 23 职业：`mch|pct|war|pld|drk|gnb|whm|sch|ast|sge|bard|dnc|blm|smn|rdm|blu|bst|mnk|drg|nin|sam|rpr|vpr`；不带 `--compare` / `--fail-below-baseline`）**

```powershell
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-acr `
  --job <job> `
  --acr-dir Output/Release/ACR `
  --schedules-dir test/AEAssist4.Simulation/Schedules `
  --seeds 1,2,3 `
  --tag baseline `
  --json artifacts/acr-eval/<job>-baseline.json `
  --markdown artifacts/acr-eval/<job>-baseline.md
```

**③ 候选版本回归对比（基线已存在时再带 `--compare` 与 `--fail-below-baseline`；基线缺失会退出 2）**

```powershell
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

- 诗人深度验收可通过 `eval-bard` 额外载入 `artifacts/fflogs/` Top-20 实机数据做横向对照。
- `eval-acr` 默认覆盖 6 个典型多机制场景：`free-390`（训练假人反应式）、`lindwurm`（timeline）、`m1s`（timeline）、`m2s`（双目标 timeline）、`m3s`（timeline）与 `aoe-3target`（三目标群攻），输出个人预期伤害、团辅贡献、总贡献、`rPPS`、团辅窗占比、各职业核心爆发命中率与溢出/浪费计数。

**④ 全量测试与零分配门禁**

```powershell
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll verify-acr --duration-sec=30
dotnet acr/test/AEAssist4.CombatRoutine.Benchmarks/bin/x64/Release/AEAssist4.CombatRoutine.Benchmarks.dll --output artifacts/CombatRoutineBenchmarks
```

> - `AEAssist4.CombatRoutine.Benchmarks.dll` 共 40 档基准，覆盖全 23 职业决策热路径及多目标 AoE 目标/减伤（`multi-target AoE targeting & mitigation`）、8 人小队治疗与团辅决策（`8-party healer & raid-buff decisions`）等基础与高密度场景。
> - 运行 `Benchmarks` 时使用默认 `10,000` 帧预热 / `100,000` 帧测量，避免手工缩小样本导致冷启动极小常量分配除以小帧数误触 `+20%` 基线门禁。
