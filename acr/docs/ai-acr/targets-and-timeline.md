# 目标模型、寿命估计与时间轴消费

## 目标模型（`Runtime/BardTarget.cs`）

`BardTarget` 为每帧重建只读值类型；`ObjectId == 0` 表示空槽，消费前须检查 `IsValid`（`ObjectId != 0 && IsPresent`）。

| 字段 | 含义 |
|---|---|
| `Id` / `ObjectId` / `DataId` / `Role` | 时间轴 id、运行期实体 id、DataId、`TimelineTargetRole`（焦点/AoE） |
| `SpawnMs` / `DespawnMs` | 时间轴预计出现/消失时刻（`null` 表示打到战末或未声明） |
| `HpPercent` / `DistanceYalms` | 当前 HP% / hitbox-aware 距离（不可读时 `null`） |
| `IsPresent` / `IsTargetable` / `IsDotBlacklisted` | 在场、可选中（含全局不可选中窗）、DoT 黑名单标志 |
| `EstimatedRemainingLifeMs` / `TargetableRemainingMs` | 预计剩余寿命 / 当前可选中段剩余（未知时 `null`） |
| `CausticRemainingMs` / `StormRemainingMs`、快照倍率 | 双 DoT 剩余时长与施加时锁定倍率 |

`BardState` 持有 `CurrentTarget`、`FocusTargetA`、`FocusTargetB`、`FocusTargetCount` 及 `IsDead`、`InFinalBurst`、`PartySize`。

- **双焦点上限**：最多对 2 个焦点目标对称展开 DoT 候选（`GreedyCandidates.Collect` 按闭式 Gain 排序）；超过 2 目标时额外敌对单位仅计入 `PlanEnemySlot.AoeCoverage`（5 码覆盖数放大 AoE 技能），不对第 3+ 目标单挂 DoT。目标编码为 `PlanTarget.EnemyOf(PlanTargetId)`，提交时由 `BardResolver` 反解为宿主 `ActionTarget`。
- **实体重生防串号（`Runtime/PlannerTargetLifecycles.cs`）**：按出现/消失边沿为 `ObjectId` 分配单调递增序号构成 `PlanTargetId`，使同一 `ObjectId` 重生后原 DoT 快照与义务作废；每帧必须成对调用 `BeginFrame`/`EndFrame`，容量满时抛异常不静默覆盖。

## 目标寿命估计（`Runtime/TargetLifeEstimator.cs`）

`TargetLifeEstimator.Estimate` 合并 `despawnMs` 与 HP 速率外推，证据不足返回 `TargetLifeSource.None`（`RemainingMs = null`），不猜测默认值：

| 规则 | 规格 |
|---|---|
| `despawnMs` 上限 | `max(0, despawnMs − nowMs)`，单独可用时置信度 `DespawnConfidence = 0.4f` |
| 双窗口 HP 外推 | 同时算观测窗（最短 `MinimumHealthWindowMs = 2000ms`，满置信 `10000ms`）与近期窗（`RecentHealthWindowMs = 4000ms`），取较早值 |
| 公式与有效条件 | `currentHp × windowMs / (earlierHp − currentHp)`（`ulong` 防溢出）；窗 < 2s、HP 未净降或 `maxHp == 0` 时无效；`currentHp == 0` 直接返回剩余 `0ms`、置信度 `1.0f` |
| 合并与消费 | 两者皆有效取 `min`（`EarlierOfBoth`）；置信度不参与定价；DoT 估值按剩余寿命截断跳窗（未知按 45s / 15 跳） |

## DoT 黑名单

`CombatTimeline.DotBlacklist` 声明禁止挂 DoT 的 `DataId`（`IsDotBlacklisted`），在 `BardPlanningKernel` 与 `GreedyCandidates.Collect` 硬过滤，世界侧同步拒绝。

## 副本轴与应对轴消费

### 副本轴（`Runtime/BardTimeline.cs` / `BardTimelineProjection.cs`）

`BardTimeline : CombatTimeline` 复用 `src/AEAssist4.CombatRoutine.Contracts/Timeline/CombatTimeline.cs` 通用查询，提供 `NowMs(in BardState)`（有轴优先 `TimelineElapsedMs`，缺省回退 `ElapsedMs`；无轴为 `BardTimeline.Empty`）。

- **窗口投影**：构造时将 `PlayerDead` 折算为 `ActionLocked`；`BardTimelineProjection.Project` 按 `offset = facts.NowMs − facts.TimelineElapsedMs`（缺 `TimelineElapsedMs` 整段不投影）将严格未来的 `Untargetable` / `ActionLocked` 按升序写入 `PlannerState.TimelineEvents`（容量 32，满时丢弃最远并计 `Dropped`）；`Invulnerable` 暂不投影。
- **战斗终点**：严格未来的 `FightEndMs` 同步写 `PlannerState.CombatEndMs` 与 `CombatEnd` 事件（`PlanFactStamp.Estimated`）。
- **爆发时段**：`BurstWindows` 来自应对轴，经 `TimelineResponseWindows.Bind` 绑定至内存快照供 `BurstAllowanceAt` 查询。

### 应对轴解析（`Policy/BardResponseMapper.cs` / `BardResponseStore.cs`）

`BardResponseMapper.TryMap` 按动作名闭集严格映射应对轴（任一项未知则整份失败）；`BardResponseStore` 按副本轴哈希 `BardResponseHash.Of(schedule)` 索引（重复哈希判 `Duplicate` 不采信）。

- **生产**：`BardAiRotationEntry.RefreshTimeline` 每帧检查 `ICombatTimeline.Current` 引用变化，换轴时对 `TimelineSchedule.Response` 映射并调用 `BardPolicy.ReplaceSchedule`（下一帧生效）；缺失/失配/映射失败保留出厂排班并按轴告警一次。
- **训练器**：`LandscapeSource.FromFile` 经 `ResponsePlanSource.Resolve` 用贴窗前原始副本轴校验哈希，落空退回 `SchedulePlan.Default` + `BardPolicyParameters.Default` 并记录 `BardResponseMiss`。显式传入 `ScenarioRunner` 的排班参数优先级高于应对轴。
