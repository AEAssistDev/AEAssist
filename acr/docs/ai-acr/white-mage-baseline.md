# 白魔法师 PvE 基线

适用 1–100 级 PvE，按客户端解锁与同步等级计算伤害收益。循环键 `AEAssist.ACR.WhiteMageAI::ai.whm`，包与职业包位于 `Output/<配置>/ACR/WhiteMageAI/`（`WhiteMageAI.dll`、`WhiteMageAI.jobpack.dll`）。

## 模块分工

| 职责 | 实现 |
|---|---|
| 包入口与时间轴 | `WhiteMagePackageEntry` 实现 `ICombatRoutinePackageHost`，将宿主 `ICombatTimeline` 注入 `WhiteMagePolicy` 并在 `OnEnter` / `OnUpdate` 零分配刷新 `AcrTimelineView` |
| 职业事实 | `WhiteMageActionTable` 声明等级动作、射程、威力、DoT 与状态；`WhiteMageGaugeModel` 维护百合与血百合 |
| 输出与时机 | `WhiteMageDamage` 以 `PriorityChain` + `readonly ref struct` 零分配求值：结合 `AcrTimelineView`（终战/停手/爆发窗/DoT 黑名单）、`RaidBuffQuery`（队友团辅检测）、平滑百合倾泻（0 溢出喂养血百合）、蓝量安全的苦难之心入爆发攒层、神圣视线临期抢救与双目标天辉维护 |
| 治疗与减伤 | `WhiteMageHealing` 按血量、治疗能力技窗口、队员位置与覆盖选招；AoE 团减（全大赦 / 节制）由宿主「自动减伤」触发 |
| 驱散 | `WhiteMageCleanse` 以康复驱散射程内队员可驱散减益 |
| 玩家控制 | `WhiteMageSettings` 提供 `heal`（自动治疗，默认开）与 `esuna`（自动康复，默认开）；复活与读条许可在宿主「技能」页配置 |

- **决策优先级（`WhiteMagePolicy`）**：紧急治疗 GCD → 康复驱散 → 常规治疗 GCD → 输出 GCD（`glare4-rescue` → `misery` → `glare4` → `dot-primary` → `dot-secondary` → `lily-blood-feed` → `holy` → `filler` → `dot-movement`）→ 空闲 oGCD（`AllowIdleOgcd` 防止低蓝空闲期卡住法令/神速咏唱）；oGCD 车道优先治疗能力技，空余插槽交输出能力技。
- **时间轴字段**：百合在 `jobGauge` 中使用 `lily`、`bloodLily`、`lilyRemainingMs`（满百合时剩余时间为 0）。
- **当前边界**：离线模拟以显式血线输入验证选招，未建治疗量/护盾吸收对账与训练模型。

## 策略评估基准（`eval-acr --job whm --seeds 1,2,3`）

| 指标 | 基线（baseline） | 当前（final） | 变化 |
|---|---:|---:|---:|
| Mean rPPS | 218.24 | 227.30 | +9.06 (+4.15%) |
| Mean Contribution | 92780.8 | 97724.7 | +4943.9 (+5.33%) |
| Support Window Share | 24.42% | 27.81% | +3.39pp |
| Dia Uptime | 94.50% | 96.93% | +2.43pp |
| Misery In Support | 2.38% | 37.04% | +34.66pp |
| Glare IV In Support | 90.00% | 93.33% | +3.33pp |
| Assize CPM | 1.52 | 1.54 | +0.02 |
| Lily Overcap | 16466.67ms | 183.33ms | -16283.34ms |
| Expired Sacred Sight | 0.00 | 0.00 | 0.00 |
| Failed Actions | 0 | 0 | 0 |

## 验证

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Release -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Release/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.WhiteMageCombatRunTests -class AEAssist4.CombatRoutine.Tests.WhiteMageStrategyBenchmarkTests
dotnet Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-acr --job whm --acr-dir Output/Release/ACR --schedules-dir test/AEAssist4.Simulation/Schedules --seeds 1,2,3
```

技能 ID、状态与等级按国服客户端核对，威力与团减按官方 7.5 [白魔法师技能指南](https://na.finalfantasyxiv.com/jobguide/whitemage/)，基础循环参考 The Balance 7.3 攻略。
