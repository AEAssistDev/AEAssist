# 投影契约（brd-projection v1）

`BardStateProjector.Project`（`acr/src/AEAssist.ACR.BardAI/Runtime/BardStateProjector.cs:146`）将每帧 `ICombatFrame` 与 `BardObservation` 投影为执行面消费的 `PlannerState`。核心原则：**不可观测的事实保持未知，禁止以 0 或满资源占位**。

## 起点与未知性编码

- **起点为 `InitEmptyUnknown`**：`BardPlanningKernel.EmptyUnknown` / `InitEmptyUnknown`（`acr/src/AEAssist.ACR.BardAI/Bard/BardPlanningKernel.cs:244-252`）将全部复唱组置为 `0` 层 + `PlanFactStamp.Unknown`、量谱槽数为 `0`、`CombatEndMs = PlannerClock.UnknownMs`。`CreateStart()`（`:205`）仅用于离线夹具。
- **三种未知性载体**：
  1. 时间哨兵 `PlannerClock.UnknownMs = long.MinValue`。
  2. 显式未知位：`PlannerState.GcdRemainingUnknown`、`AnimationLockUnknown`（`acr/src/AEAssist.ACR.BardAI/Planning/PlannerState.cs:51,66`），默认 `false`（已知）；`IsGcdReady` 为 `!GcdRemainingUnknown && GcdRemainingMs <= 0`。
  3. 事实戳 `PlanFactStamp`（`acr/src/AEAssist.ACR.BardAI/Planning/PlanFactStamp.cs`）：零值为未知，`IsReliable` 区分实测/精确值与估计值。

## 字段矩阵（`BardProjectionMatrix`）

机器可核对的 28 行定义（5 组、来源档 `Observed`/`Derived`/`Absent`、用途档 `Legality`/`Valuation`）位于 `acr/src/AEAssist.ACR.BardAI/Runtime/BardProjectionMatrix.cs`。

- `Legality` 字段未知时拒绝依赖该字段的动作提交。
- `Valuation` 字段未知时可保守估计并保留缺口标注。

### 1. `gcd-and-recast`

| 字段名 | 来源 | 用途 | 投影与未知性规则 |
|---|---|---|---|
| `GcdRemainingMs` | `Observed` | `Legality` | 取 `ExecutionWindow.GcdRemainingMs`；缺失置 `UnknownMs` 且 `GcdRemainingUnknown = true` |
| `GcdDurationMs` | `Derived` | `Valuation` | 帧报单槽时长优先，缺失回退 `GeneratedFacts.GcdSlotMs`（无未知位） |
| `AnimationLockRemainingMs` | `Observed` | `Legality` | 取 `ExecutionWindow.AnimationLockRemainingMs`；缺失置 `UnknownMs` 且 `AnimationLockUnknown = true` |
| `RecastGroups[].Charges` | `Observed` | `Legality` | 经 `BardActionTable.GroupKeyOf` 归组（独占动作 `ExclusiveGroupBase + ActionId`）；读得填 `CurrentCharges` + `Observed`（同组取最大层数），读不到留 `0` + `Unknown` |
| `RecastGroups[].NextChargeAtMs` | `Derived` | `Legality` | 由 `NextChargeRemainingMs` 或单层复唱换算绝对时刻；满层时为 `UnknownMs` |
| `InFlight[]` | `Observed` | `Legality` | 按 `AttemptId` 折叠 `ExecutionHistory`，仅收录未终态条目；截断时为下界 |
| `CastActionId/CastRemainingMs` | `Observed` | `Legality` | 读条中取帧值，未读条写已知 `0` |

### 2. `self-statuses-and-gauge`

| 字段名 | 来源 | 用途 | 投影与未知性规则 |
|---|---|---|---|
| `SelfStatuses[]` | `Observed` | `Legality` | `TargetObjectId == 玩家`，绝对到期时刻；到期不可得写 `UnknownMs`；容量 16 满时记 `DroppedSelfStatuses` |
| `ActiveSong` / `SongRemainingMs` / `Repertoire/SoulVoice` / `CodaMage/CodaArmy/CodaWanderer` | `Observed` | `Legality` | `JobGauge` 为 null 时不写任何量谱槽并记缺口；尾声按三槽内容归类至三种枚举位 |
| `MuseStacks/MuseRemainingMs/EthosStacks/EthosRemainingMs` | `Absent` | `Valuation` | `BardGauge` 契约无此字段 |
| `GlobalProcTicks` | `Absent` | `Valuation` | `BardGauge` 契约无此字段 |

### 3. `target-instances`

| 字段名 | 来源 | 用途 | 投影与未知性规则 |
|---|---|---|---|
| `Enemies[].Identity` | `Derived` | `Legality` | `PlanTargetId.For(ObjectId, 生命周期代次)`，按 `ObjectId` 去重，容量 4 满记 `DroppedTargets` |
| `Enemies[].IsTargetable` | `Observed` | `Legality` | 取 `BardTarget.IsTargetable` |
| `Enemies[].Hp/MaxHp/HasKnownHp` | `Observed` | `Valuation` | 0..100 相对百分比；缺失置 `HasKnownHp = false` |
| `Enemies[].DistanceMilliYalms` | `Observed` | `Legality` | 千分之一码；未知显式为 `-1` |
| `Enemies[].HitboxRadiusMilliYalms` | `Absent` | `Valuation` | 恒 `-1` |
| `Enemies[].DotSlots` | `Observed` | `Valuation` | 收录目标上来源为玩家或来源未知的状态（容量 8 满记 `DroppedEnemyStatuses`）；DoT 面板快照恒 `PlanDotSnapshot.Unlocked` |

### 4. `party-controls-obligations-timeline`

| 字段名 | 来源 | 用途 | 投影与未知性规则 |
|---|---|---|---|
| `PartyBuffActive/NextPartyBuffMs` | `Absent` | `Valuation` | `PlannerState` 无对应字段 |
| `Constraints` | `Derived` | `Legality` | 经 `BardPlanningKernel` 构造参数注入 |
| `Obligations[]` | `Absent` | `Valuation` | 无投影写入点 |
| `TimelineEvents[]` | 矩阵标 `Absent`；宿主发布非空 `BardTimeline` 时由 `BardTimelineProjection.Project` 写入 | `Legality` | 宿主未发布轴（`BardTimeline.Empty`）时不写入；截断时向 `ProjectionGaps` 追加 `TimelineEvents[]:truncated` |
| `Phase` | `Absent` | `Valuation` | 无投影写入点 |

此外，`BardStateProjector.Project` 同步投影 `InBurstWindow`、`BurstWindowKnown`、`NextBurstInMs`（来自 `observation.Timeline.BurstWindows`）、`InFinalBurst` 与 `BurstCycleMs`。

### 5. `provenance-and-gaps`

| 字段名 | 来源 | 用途 | 投影与未知性规则 |
|---|---|---|---|
| `Versions` | `Derived` | `Legality` | 仅对离散观测事实计算版本号，排除连续剩余时间与 HP/距离 |
| `RuntimeSessionId/SamplerGeneration` | `Observed` | `Legality` | `Header.RuntimeSessionId == 0` 时记缺口 |
| `HistoryCutoffMs` | `Observed` | `Legality` | `CutoffMs > 0` 或 `Events.Loss.Kind != Complete` 时记缺口 |

`ProjectGaps`（`BardStateProjector.cs:486`）仅记录影响决策的缺口：GCD 剩余未知、动画锁未知、历史截断、事件丢失（`HistoryCutoffMs:event-loss`）、会话号缺失、时间轴事件截断。

## `CombatEndMs` 语义

`PlannerState.CombatEndMs` 不写入规划视界（`horizonMs`）。仅当 `BardTimeline` 声明了未来 `FightEndMs` 时，由 `BardTimelineProjection.Project` 以 `PlanFactStamp.Estimated` 写入；声明已过去或无时间轴时保持 `PlannerClock.UnknownMs`。
