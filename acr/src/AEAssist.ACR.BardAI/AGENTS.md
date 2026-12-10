# AEAssist.ACR.BardAI — 诗人包

产物 `Output/<配置>/ACR/BardAI/BardAI.dll`（目录名与入口程序集名一致，`PackageId = "AEAssist.ACR.BardAI"`）；`RotationId = "ai.bard"`，100 级。最多 2 个 `focus` 目标，>2 时主目标 + AoE；快死目标不刷 DoT，DoT 黑名单按时间轴 `data_id` 屏蔽。总览见 [`README`](../../docs/ai-acr/README.md)。

决策面唯一出口：约束集生成候选 + `IPolicyProvider`（默认 `GreedyPolicy`）。`BardResolver` 将当帧投影为合法候选与即时收益，包内不装载模型；开窗与歌轴由 `Policy/` 驱动，药水由 `BardPotionRule` 判定。

## 直属类型

- `BardAiPackageEntry`：`IRoutinePackage` 入口，持有 `BardControl`。
- `BardAiRotationEntry`：唯一 rotation 组合入口（catalog / 起手 / lane resolver / 命令 / UI / `OnEnter`）。
- `BardAiSettings`：控制面 schema（控件、热键、mutation、预设）。
- `BardAiCommands`：`SuppressBurst` / `SuppressDot` 及时间轴防御命令（`Troubadour` / `NaturesMinne` / `WardensPaean` / `ArmsLength`）；`SelectMitigation` 响应宿主 AoE 减伤请求。

## 目录

| 目录 | 职责 |
|---|---|
| `Planning/` | 职业无关规划内核：`PlannerState`、`IPlanningKernel`、`PlanConstraintSet`、事件/状态/目标/风险纯值类型（命名空间 `AEAssist4.CombatRoutine.Ai.Planning`） |
| `Bard/` | 诗人规划内核实现（`BardPlanningKernel`）、机制事实、歌轴周期（`BardSongCycle`）、起手与 DoT 刷新门（`BardDotRefreshGate`） |
| `Runtime/` | 单帧观测、跨帧记忆、死亡恢复、执行编排（`BardResolver`、`BardPolicy`、`BardPolicyOptions`、`BardControl`） |
| `Policy/` | 策略数据与排班：`SchedulePlan`、`BardPolicyParameters`、`BardScheduler`、`BardScheduleArbiter`、`ScheduleFingerprint` |
| `Valuation/` | 职业动作目录（`BardActions`）、伤害 / DoT / 歌估值 |
| `Decision/` | 候选生成（`GreedyCandidates`）、策略选择（`GreedyPolicy`）、即时收益（`BardExpectedGain`）、安全与机制规则（`BardSafetyPolicy`、`PitchPerfectHoldRule`、`BardPotionRule`） |
| `Diagnostics/` | 只读诊断面与提交测量接缝 |
| `loc/` | 内嵌 `zh-CN.json` / `en.json`，两份键集合必须一致 |

## 运行时行为

- **帧刷新顺序**（`BardResolver.Refresh`）：每帧一次，两条 lane 共用投影。顺序为 `BardControl.Advance` → 设置同步 → `BardObservation.Refresh` / DoT 快照写回 → `BardSafetyPolicy.TryGetForcedRefresh` → `BardConstraintSource.ObservePrune` → 约束原子重建（`ContributeMerged`）→ `BardConstraintScope` → `BardStateProjector.Project`。
- **选择与打分**：`GreedyPolicy` 按依赖偏序 → 软裁少者 → 最大 Gain → 目录序号小者选择；直伤由 `BardRewardModel.DirectRewardOf` 计算，DoT 按「刷新有效跳数 × 新快照 − 覆盖剩余跳数 × 旧快照 − 反事实基线」计分，绝峰箭计入灵魂之声存量。
- **排班与强制交出**：零威力动作（三件爆发开关、纷乱箭、三首歌）不走收益排序，由 `BardScheduleArbiter.TryForce` 到点强制交出（受死亡恢复爆发锁拦截）。`BardScheduleArbiter.MinWeaveSlotsToYield = 2`。
- **候选门与机制规则**：`GreedyCandidates` 叠加 `kernel.IsLegalIgnoringConstraints` 与 `BardCandidateGate`（硬禁令 + 裁剪 ledger）；`Decision/PitchPerfectHoldRule` 在 oGCD 车道默认剔除未到顶且歌不断时的 `PitchPerfect`（记 `HeuristicPrune`）。
- **织入与药水护栏**：每 GCD 周期至多 2 发 oGCD（与 `RemainingWeaveCapacity` 取小）；爆发药受 `BardPotionRule` 与 `BardResolver.PotionHoldMs = 2_000` 防重交保护。
- **时间轴、安全与恢复**：爆发窗只读时间轴声明（`BardTimeline.BurstAllowanceAt`），无声明时 `InBurstWindow = true` 且 `BurstWindowKnown = false`；`BardSafetyPolicy.TryGetForcedRefresh` 命中时直接改判续期（冗余经 `ClampSafetyMs` 夹到 0–5 秒）；`BardRecoveryController` 处理死亡边沿与爆发锁；预拉窗内零威力动作不发。

## 策略数据

- `SchedulePlan.Default`：
  - `SchedulePlan.Default.BurstHead`：`101@0 / 118@1 / 25785@1 / 107@3`，织入槽 `WeaveSlot` 全为 `0`。
  - `BurstHeadStep(uint ActionId, int GcdOffset, int? GcdOffsetWhenHeadUnweavable = null, int WeaveSlot = 0)`（`SchedulePlan.cs` 内的 record struct），到期时刻 = `_burstAnchorMs + EffectiveOffsetOf(item) * GcdSlotMs + Math.Max(0, WeaveSlot) * WeaveLockBudgetMs`（`BardScheduler.DueAt`，`BardScheduler.WeaveLockBudgetMs = 600`；同 GCD 比较 `WeaveSlot` 与表序在 `BardScheduler.TryDueBurst` 的选取循环与 `BardScheduler.IsEarlierWeaveSlot`）。
  - `SchedulePlan.Default.ApexHold = (16496, 8000, 12000)`；`SchedulePlan.Default.BurstHeadHold = [3560]`；`SchedulePlan.Default.WindowTailDot = null`。
- 歌轴余量：`BardSongCycle.DefaultCycleSlackMs = 0`。
- `BardPolicyParameters`：`BardPolicyParameters.SongCutWeaveLeadMs = 800`、`BardPolicyParameters.BurstStepSkipGraceMs = 5_000`、`BardPolicyParameters.SongCutRetryMs = 1_000`；无消费者的字段不得存在。
- 逐项依据见 [`docs/ai-acr/policy-values.md`](../../docs/ai-acr/policy-values.md)。

## 约定

1. 包内不读文件、不读时钟、不持有 frame；决策只用回调期帧。
2. `BardJobFacts`（`acr/src/AEAssist4.JobPack.Bard`）为职业事实唯一源。
3. `BardAction` 枚举序号为 append-only，改动需与动作事实表同步。
4. 设置读错抛 `SettingAccessException`；控件与热键必须在两份 `loc/` 中成对存在。
5. 命名空间：`AEAssist.ACR.BardAI.{Runtime,Policy,Valuation,Decision,Diagnostics,Bard}`；`Planning/` 使用 `AEAssist4.CombatRoutine.Ai.Planning`。

## 验证

```powershell
dotnet build acr/src/AEAssist.ACR.BardAI -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll ai-run
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research
```
