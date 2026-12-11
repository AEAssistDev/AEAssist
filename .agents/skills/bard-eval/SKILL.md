---
name: bard-eval
description: 评估 BardAI 的一次改动或一个版本打得好不好时使用——按五条原则逐项核对，结合无头战斗运行、时间轴联动与零分配基准给出可复现的读数。
---

# BardAI 效果评估

用途：一次改动能不能进、一个版本到底表现如何。**按五条原则结合自动化模拟与基准实测核对，不再依赖离线搜索或已退场的 Trainer/Fidelity 管线。**

基线说明见 [`acr/docs/ai-acr/bard-baseline.md`](../../../acr/docs/ai-acr/bard-baseline.md) 与 [`acr/docs/ai-acr/negative-results.md`](../../../acr/docs/ai-acr/negative-results.md)。

## 两步验证

**① 构建与运行诗人行为 / 时间轴 / 控制测试集**

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -namespace AEAssist4.CombatRoutine.Tests.Bard
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll verify-acr --acr=BardAI --duration-sec=30
```

**② 运行决策热路径分配基准（确保 ≤ 64 B/frame）**

```powershell
$env:AE4_BENCH_WARMUP_FRAMES='500'; $env:AE4_BENCH_FRAMES='2000'
dotnet acr/test/AEAssist4.CombatRoutine.Benchmarks/bin/x64/Release/AEAssist4.CombatRoutine.Benchmarks.dll --output artifacts/CombatRoutineBenchmarks
```

## 五条核对原则

| 原则 | 核对要点 | 验收入口 |
|---|---|---|
| 1 对齐 | 猛者强击 → 战斗之声 → 光明神 → 纷乱箭序、3G 落点与爆发药对齐；爆发终结技与绝峰/爆裂箭落入爆发窗 | `BardCombatRunTests` |
| 2 战歌与冷却 | 放浪神 → 贤者 → 军神（43s / 43s / 34s）零断档；切歌前 PP 泄栈；九天/侧风/碎心箭无长期溢出 | `BardCombatRunTests`、`BardPriorityRuleTests` |
| 3 DoT 维护 | 双 DoT 覆盖率 ≥ 95%、安全续期先于填充、双目标聚焦、跳过快死目标与时间轴 `DotBlacklist` | `BardCombatRunTests`、`BardTimelineIntegrationTests` |
| 4 AoE 与细节 | 纷乱箭配辉煌箭/影噬箭、≥ 2 目标切群怪填充与死亡箭雨、倒计时预拉守卫 | `BardCombatRunTests`、`BardPriorityRuleTests` |
| 5 控制与时间轴 | 开关/禁技/限时抑制 0 违规、时间轴 `BurstWindows` / 防御命令 / C# 脚本联调、死亡恢复爆发锁 | `BardControlAndDefensiveTests`、`BardTimelineIntegrationTests` |
