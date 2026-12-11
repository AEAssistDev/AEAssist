---
name: bard-eval
description: 对 BardAI 做专项深度验收或评估一次改动/版本表现时使用——按五条原则逐项核对，结合 6 个诗人测试类、15 场景 `eval-bard`（含 FFLogs Top-20 横向对照）与零分配基准给出可复现读数；mch/pct/war/whm 或跨职业 6 场景优化使用 acr-strategy-eval。
---

# BardAI 效果评估

用途：一次改动能不能进、一个版本到底表现如何。**按五条原则结合自动化模拟与基准实测核对，不再依赖离线搜索或已退场的 Trainer/Fidelity 管线。**

基线说明见 [`acr/docs/ai-acr/bard-baseline.md`](../../../acr/docs/ai-acr/bard-baseline.md) 与 [`acr/docs/ai-acr/negative-results.md`](../../../acr/docs/ai-acr/negative-results.md)。

## 三步验证与自动化对比

**① 构建与运行诗人行为 / 规则 / 基准测试集与 L1–L5 合同校验**

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.BardCombatRunTests -class AEAssist4.CombatRoutine.Tests.BardPriorityRuleTests -class AEAssist4.CombatRoutine.Tests.BardControlAndDefensiveTests -class AEAssist4.CombatRoutine.Tests.BardTimelineIntegrationTests -class AEAssist4.CombatRoutine.Tests.BardStrategyBenchmarkTests -class AEAssist4.CombatRoutine.Tests.Bard.ProfileFingerprintTests
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll verify-acr --acr=BardAI --duration-sec=30
```

**② 运行 15 场景多种子自动化评估与 FFLogs Top-20 对比**

首次在干净工作树采集基线时，**不要传 `--compare` 与 `--fail-below-baseline`**（基线文件不存在会直接退出 2）：

```powershell
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-bard `
  --acr-dir Output/Release/ACR `
  --schedules-dir test/AEAssist4.Simulation/Schedules `
  --fflogs-dir artifacts/fflogs `
  --seeds 1,2,3,4,5 `
  --tag baseline `
  --json artifacts/bard-eval/baseline.json `
  --markdown artifacts/bard-eval/baseline.md
```

基线文件已存在后，运行候选版本对比并启用防退化门禁：

```powershell
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-bard `
  --acr-dir Output/Release/ACR `
  --schedules-dir test/AEAssist4.Simulation/Schedules `
  --fflogs-dir artifacts/fflogs `
  --seeds 1,2,3,4,5 `
  --tag candidate `
  --json artifacts/bard-eval/candidate.json `
  --markdown artifacts/bard-eval/candidate.md `
  --compare artifacts/bard-eval/baseline.json `
  --fail-below-baseline
```

**③ 运行决策热路径分配基准（确保 ≤ 64 B/frame）**

```powershell
dotnet acr/test/AEAssist4.CombatRoutine.Benchmarks/bin/x64/Release/AEAssist4.CombatRoutine.Benchmarks.dll --output artifacts/CombatRoutineBenchmarks
```

## 五条核对原则

| 原则 | 核对要点 | 验收入口 |
|---|---|---|
| 1 对齐 | 猛者强击 → 战斗之声 → 光明神 → 纷乱箭序、起手 3800ms 爆发药对齐；终结技、侧风、绝峰与军神攒层碎心落入满爆发/团辅窗 | `BardCombatRunTests`、`BardPriorityRuleTests`、`BardStrategyBenchmarkTests` |
| 2 战歌与冷却 | 放浪神 → 贤者 → 军神（43s / 43s / 34s）零断档；切歌/终战前 PP 泄栈；贤者自由泄碎心、九天/侧风/碎心箭防溢出 | `BardCombatRunTests`、`BardPriorityRuleTests`、`eval-bard` |
| 3 DoT 维护 | 双 DoT 覆盖率 ≥ 95%、安全续期先于填充、双目标聚焦、跳过快死目标与时间轴 `DotBlacklist` | `BardCombatRunTests`、`BardTimelineIntegrationTests` |
| 4 AoE 与细节 | 纷乱箭配辉煌箭/影噬箭、≥ 2 目标切群怪填充与死亡箭雨、倒计时预拉守卫 | `BardCombatRunTests`、`BardPriorityRuleTests` |
| 5 控制与时间轴 | 开关/禁技/限时抑制 0 违规、时间轴 `BurstWindows` / 防御命令 / C# 脚本联调、死亡恢复爆发锁 | `BardControlAndDefensiveTests`、`BardTimelineIntegrationTests` |
