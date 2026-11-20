> 回答什么问题 / 读者 / 不回答什么：回答策略眼里的目标有哪些字段、寿命怎么估、DoT 黑名单怎么生效、时间轴提供与不提供什么；读者是改目标模型或接时间轴的人；不回答估值公式（见 [valuation.md](valuation.md)）与恢复状态机（见 [recovery.md](recovery.md)）。

> 代码行号锚定当前工作树。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 目标事实与时间轴类型的消费者是 L1：给每个已用敌人各生成一条候选，按 `PlanEnemySlot.AoeCoverage` 放大群体技能；恢复期补 DoT 归 `BardRecoveryController`。

# 目标模型

`BardTarget` 是按帧重建的**值**，不是世界状态的第二份真值（`BardTarget.cs:10-18`）。

| 字段 | 含义 | 出处 |
|---|---|---|
| `Id` / `ObjectId` / `DataId` | 时间轴稳定 id、运行期 object id、游戏 DataId | `BardTarget.cs:20-22` |
| `Role` | 焦点或 AoE | `BardTarget.cs:23` |
| `SpawnMs` / `DespawnMs` | 时间轴预计出现 / 消失时刻；`DespawnMs` 为 null = 打到战斗结束或没声明 | `BardTarget.cs:24-25` |
| `HpPercent` | 当前 HP 百分比；null = 读不到 | `BardTarget.cs:26` |
| `IsPresent` / `IsTargetable` | 是否在场、是否可选中（已含全局不可选中窗） | `BardTarget.cs:27-28` |
| `IsDotBlacklisted` | 该 DataId 是否在 DoT 黑名单上 | `BardTarget.cs:29` |
| `EstimatedRemainingLifeMs` | 预计还能活多久；null = 证据不足 | `BardTarget.cs:30` |
| `TargetableRemainingMs` | 当前可选中段还剩多久；null = 不知道 | `BardTarget.cs:31` |
| `Caustic/StormRemainingMs`、快照倍率 | 两条 DoT 的剩余与施加快照 | `BardTarget.cs:32-35` |
| `DistanceYalms` | hitbox-aware 距离；null = 位置读不到 | `BardTarget.cs:37-38` |

判定属性：`IsValid` 要求 `ObjectId != 0 && IsPresent`（`BardTarget.cs:40-41`）；`IsAttackable = IsValid && IsTargetable`（`:43-44`）；`HasCaustic` / `HasStorm`（`:46-48`）。

策略帧上的槽位：`CurrentTarget` / `FocusTargetA` / `FocusTargetB` / `FocusTargetCount`（`BardState.cs:72-84`）；`IsDead` 是反应式事实（`:92-96`）。

# 两个焦点与目标上限

- 上限是 2：两个焦点对称，都只是给另一方续 DoT，不建主 / 副切换规则；切走不会让旧目标身上的 DoT 停跳，所以没有切换代价（`GreedyCandidates.Collect` 对每个已用敌人各生成一条候选、L1 按 Gain 选）。
- 超过两个可攻击目标时，多出来的只做 AoE 命中，不单独上 DoT（`PlanEnemySlot.AoeCoverage` 只放大群体技能的 Gain，`GreedyCandidates.Collect` 的 `coverage` 乘子）。
- 双焦点各自的 DoT 候选都在候选域里，由 L1 的 Gain 比较决定这一发续谁的；没有单独的短视界仲裁步骤。
- 当前目标缺任一条 DoT 或快到期时，它的 DoT 候选 Gain 更高（`BardExpectedGain.DotDelta` 里"新增有效跳数"更多），自然胜出；没有单独的 8 000 ms 门槛。
- 目标写进 `PlanAction.Target`（`PlanTarget.EnemyOf`），提交时再反解成宿主 `ActionTarget`（`BardResolver.HostileTarget`）。
- 测试：`ADeadPlayerNeverActs`、`ClusteredTargetsMakeTheAreaActionWinTheGcd`、`TheCoverageMultipliesTheGainOfAnAreaAction`（`BardResolverTests` / `BardAoeCoverageTests`）。

# 目标寿命估计

`TargetLifeEstimator` 是纯函数：把「时间轴说它什么时候消失」与「最近一段时间的 HP 损失外推」折成一个 `EstimatedRemainingLifeMs`，两者都有时取更早的；证据不足返回 null，不猜（`TargetLifeEstimator.cs:28-41`）。

| 规则 | 出处 |
|---|---|
| `despawnMs` 是上限，不是真值；HP 掉得更快时以 HP 为准 | `TargetLifeEstimator.cs:32-35` |
| HP 外推只认可观测窗口内的净损失；窗口短于 2 秒 / HP 没掉 / 没有最大 HP 时证据不成立 | `TargetLifeEstimator.cs:34-35`、`:52-57` |
| HP 已经是 0：剩余 0、置信度 1，唯一不需要窗口的 HP 结论 | `TargetLifeEstimator.cs:36`、`:72-90` |
| 置信度只描述证据强度，不参与定价 | `TargetLifeEstimator.cs:37-38` |
| 两者都有时取 `min(despawnRemaining, healthRemaining)` | `TargetLifeEstimator.cs:87-90` |

HP 外推式：`current × 观测窗口 / (earlier − current)`，中间量用 `ulong` 防溢出（`TargetLifeEstimator.cs:93-114`）。

消费侧：

- DoT 定价按 `min(15, floor(预计剩余寿命 / 3 000))` 剪跳数；没有证据时按 15（`BardExpectedGain.SlotValue` 用 `PlanEnemySlot.EstimatedRemainingLifeMs` 截断终点）。
- 快死目标不铺 / 不刷 DoT：剩余跳数少 ⇒ 新增有效跳数少 ⇒ Gain 本身就低，不需要额外规则。测试：`DespawnIsAnUpperBoundWhenThereIsNoHealthEvidence`、`HealthRateWinsWhenItSaysTheTargetDiesBeforeDespawn`（`TargetLifeEstimatorTests`）。

# DoT 黑名单

- 时间轴声明「不可施加 DoT」的 `dataId`（`CombatTimeline.DotBlacklist`、`CombatTimeline.IsDotBlacklisted`）。
- 构造时只搬 `DotBlacklist[i].DataId`。
- 硬约束：三条 DoT 动作不进候选——`kernel.IsLegal` 拒（`BardPlanningKernel` 的目标侧判据）+ `GreedyCandidates.Collect` 的位过滤；世界侧也拒绝。
- 测试：`DotBlacklistRemovesAllThreeDotActionsFromThePolicyCandidates`（`BardTargetModelTests`）。

# 时间轴消费

`BardTimeline : CombatTimeline` 是外部输入：限制窗口 + 可选 `FightEndMs` + 目标表 + DoT 黑名单 + 爆发时段。通用查询全部在 `src/AEAssist4.CombatRoutine.Contracts/Timeline/CombatTimeline.cs`，诗人子类只增加按 `BardState` 取当前时刻的 `NowMs`。

| 输入 | 是否进入 `BardTimeline` | 说明 |
|---|---|---|
| 不可选中 / 锁行动 / 免疫窗口 | 是；`PlayerDead` 折算成 `ActionLocked` | 基类构造时归一化 |
| 战斗总长 `LengthMs` | 是，转成 `FightEndMs`；≤ 0 时为 null | 估计值 |
| 目标表 | 是，原样带上 | 绑定 live actor 由观测层做 |
| DoT 黑名单 | 是 | `DotBlacklist[i].DataId` |
| `TimelineSchedule.BurstWindows` | 是 | 由 `BurstAllowanceAt` 查询；**数据来自应对轴**（`Schedules/responses/<id>.json`，经 `TimelineResponseWindows.Bind` 贴回内存快照），副本轴 schema 3 不再携带它 |

训练器与生产读的是同一份应对轴，只是入口不同：`LandscapeSource.FromFile` 读完两份文件后调 `ResponsePlanSource.Resolve(未贴窗的副本轴, 应对轴 JSON, origin)`——用**贴窗之前**的 `schedule` 段重算哈希（贴窗后的快照哈希必然对不上），命中则取应对轴里的排班与两个容差，落空（没有文件 / `HashMismatch` / 动作名翻不成排班 / 长度不符）落回 `SchedulePlan.Default` + `BardPolicyParameters.Default` 并把 `BardResponseMiss` 带在 `ScenarioLandscape.ResponsePlan` 上。`ScenarioRunner` 里显式传入的 plan/parameters 优先于它，所以求解器逐候选换排班不受影响。测试：`ResponsePlanSourceTests`（`AShippedAxisResolvesItsResponsePlan` / `AStaleResponseFallsBackToTheProductionDefault` / `NoResponseAtAllIsTheProductionDefault`）。

生产不走文件路径：宿主把应对轴随快照一起交给包（`TimelineSchedule.Response`），`BardAiRotationEntry.ApplyResponse` 在换轴时用 `BardResponseMapper.TryMap` 翻成排班与两个容差，经 `BardPolicy.ReplaceSchedule` 换掉出厂值（下一帧生效）；没有应对轴保持出厂，指纹对不上或翻不成只告警一次。测试：`BardTimelineWiringTests.RotationEntryAppliesTheResponseAxisSchedule` / `RotationEntryKeepsTheFactoryScheduleWhenTheResponseDoesNotMatch`。

时基：窗口的 t=0 是战斗开始；查询一律走 `BardTimeline.NowMs`，优先 `BardState.TimelineElapsedMs`，没有这条事实才退回 `ElapsedMs`。没有时间轴时是 `BardTimeline.Empty`，开窗只看固定队友相位。

生产接线：`BardAiRotationEntry` 从宿主 `ICombatTimeline` 取当前快照，缺省 `Empty` 并打一条可见日志，两条 lane 每帧检查换轴（`BardAiRotationEntry.RefreshTimeline`）。测试：`AdapterMapsWindowsAndSupportsTheCombinedTimelineClock`、`AdapterMapsTargetsAndDotBlacklistWithoutInventingBinding`、`TimelineClockPrefersCombatElapsedButFallsBackToElapsedWithoutATimeline`、`RotationEntryProjectsTheHostTimelineIntoThePolicy`（`BardTimelineWiringTests`）。