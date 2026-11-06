> 回答什么问题 / 读者 / 不回答什么：回答策略眼里的目标有哪些字段、寿命怎么估、DoT 黑名单怎么生效、时间轴提供与不提供什么；读者是改目标模型或接时间轴的人；不回答估值公式（见 [valuation.md](valuation.md)）与恢复状态机（见 [recovery.md](recovery.md)）。

> 代码行号锚定 2026-10-25 的 A8/B 收口（本轮重钉）。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 目标态：双焦点仲裁从 `BardPolicy` 抽成 `BardTargetArbiter`，恢复期补 DoT 归 `BardRecoveryController`；目标事实与时间轴类型本身保留。本文只写目标模型与时间轴消费，不写 388 维布局。

# 目标模型

`BardTarget` 是按帧重建的**值**，不是世界状态的第二份真值（`BardTarget.cs:5-13`）。

| 字段 | 含义 | 出处 |
|---|---|---|
| `Id` / `ObjectId` / `DataId` | 时间轴稳定 id、运行期 object id、游戏 DataId | `BardTarget.cs:15-17` |
| `Role` | 焦点或 AoE | `BardTarget.cs:18` |
| `SpawnMs` / `DespawnMs` | 时间轴预计出现 / 消失时刻；`DespawnMs` 为 null = 打到战斗结束或没声明 | `BardTarget.cs:19-20` |
| `HpPercent` | 当前 HP 百分比；null = 读不到 | `BardTarget.cs:21` |
| `IsPresent` / `IsTargetable` | 是否在场、是否可选中（已含全局不可选中窗） | `BardTarget.cs:22-23` |
| `IsDotBlacklisted` | 该 DataId 是否在 DoT 黑名单上 | `BardTarget.cs:24` |
| `EstimatedRemainingLifeMs` | 预计还能活多久；null = 证据不足 | `BardTarget.cs:25` |
| `TargetableRemainingMs` | 当前可选中段还剩多久；null = 不知道 | `BardTarget.cs:26` |
| `Caustic/StormRemainingMs`、快照倍率 | 两条 DoT 的剩余与施加快照 | `BardTarget.cs:27-30` |
| `DistanceYalms` | hitbox-aware 距离；null = 位置读不到 | `BardTarget.cs:32-33` |

判定属性：`IsValid` 要求 `ObjectId != 0 && IsPresent`（`BardTarget.cs:35-36`）；`IsFocus`（`:38`）；`IsAttackable = IsValid && IsTargetable`（`:40-41`）；`HasCaustic` / `HasStorm`（`:43-45`）。

策略帧上的槽位：`CurrentTarget` / `FocusTargetA` / `FocusTargetB` / `FocusTargetCount`（`BardState.cs:72-84`）；`IsDead` 是反应式事实（`:92-96`）。

# 两个焦点与目标上限

- 上限是 2：两个焦点对称，都只是给另一方续 DoT，不建主 / 副切换规则；切走不会让旧目标身上的 DoT 停跳，所以没有切换代价（`BardTargetArbiter` 的目标；HEAD 在 `BardPolicy.EnsureSequenceDecision` 的双焦点段）。
- 超过两个可攻击目标时，多出来的只做 AoE 命中，不单独上 DoT（`BardDamageModel.cs:171` 的命中数只放大 AoE 伤害）。
- 双焦点各以自己为根跑一次短视界；另一个焦点只采纳 **DoT 首格**，且要求它高于当前目标首格（`BardTargetArbiter`）。
- 当前目标缺任一条 DoT 或 8 秒内到期时，本帧优先当前目标；HEAD 的门槛是字面量 8 000 ms，A4 收进 `BardTargetArbiter` / `BardTuning`。
- 另一个焦点缺哪条 DoT 先补哪条；目标写进 `BardSequenceDecision.Target`，执行时用显式 ObjectId（`BardSequenceSearch.BardSequenceDecision.Target`）。
- 测试：`ObservationBindsTwoFocusTargetsAndKeepsTheirDotsIndependent`、`PolicyMaintainsTheOtherFocusDotWithAnExplicitTarget`、`MissingDotOnTheCurrentTargetIsHandledBeforeTheOtherFocus`、`StructuralDotDoesNotStealAHighValueCurrentTargetGcd`（`BardTargetModelTests`）。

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

- DoT 定价与束搜索的终止存量按 `min(15, floor(预计剩余寿命 / 3 000))` 剪跳数；没有证据时按 15（`BardSequenceSearch.TerminalStock`、`BardDotValuation.TicksLeft`）。
- 快死目标不铺 / 不刷 DoT。测试：`ShortLivedTargetIsNotGivenADot`、`CausticBitePricingUsesTheTargetsRemainingTicks`、`StormbitePricingUsesTheTargetsRemainingTicks`（`BardTargetModelTests`）、`DespawnIsAnUpperBoundWhenThereIsNoHealthEvidence`、`HealthRateWinsWhenItSaysTheTargetDiesBeforeDespawn`（`TargetLifeEstimatorTests`）。

# DoT 黑名单

- 时间轴声明「不可施加 DoT」的 `dataId`（`BardTimeline.DotBlacklist`、`BardTimeline.IsDotBlacklisted`，`BardTimeline.cs:69-82`）。
- 适配器只搬 `DotBlacklist[i].DataId`（`BardTimelineAdapter.cs:35-37`）。
- 硬约束：三条 DoT 动作不进候选（`BardSequenceSearch.cs:384-385`）；世界侧也拒绝。
- 测试：`DotBlacklistRemovesAllThreeDotActionsFromThePolicyCandidates`（`BardTargetModelTests`）。

# 时间轴消费

`BardTimeline` 是外部输入：若干限制窗口 + 可选 `FightEndMs` + 目标表 + DoT 黑名单（`BardTimeline.cs:27-61`）。

| 输入 | 是否进入 `BardTimeline` | 出处 |
|---|---|---|
| 不可选中 / 锁行动 / 免疫窗口 | 是；`PlayerDead` 映射成 `ActionLocked` | `BardTimelineAdapter.cs:19-33`、`:28-29` |
| 战斗总长 `LengthMs` | 是，转成 `FightEndMs`；≤ 0 时为 null | `BardTimelineAdapter.cs:39-43` |
| 目标表 | 是，原样带上，绑定 live actor 由观测层做 | `BardTimelineAdapter.cs:39-43` |
| DoT 黑名单 | 是 | `BardTimelineAdapter.cs:35-37` |
| `TimelineSchedule.BurstWindows`（爆发开 / 关时段） | **否**；适配器不读、`BardTimeline` 也没有这个字段 | `BardTimelineAdapter.cs:14-44` |

时基：窗口的 t=0 是战斗开始；查询一律走 `BardTimeline.NowMs`，优先 `BardState.TimelineElapsedMs`，没有这条事实才退回 `ElapsedMs`（`BardTimeline.cs:177-179`、`BardState.cs:61-66`）。没有时间轴时是 `BardTimeline.Empty`（`BardTimeline.cs:24-25`），开窗只看固定队友相位。

生产接线：`BardAiRotationEntry` 从宿主 `ICombatTimeline` 取当前快照，缺省 `Empty` 并打一条可见日志，两条 lane 每帧检查换轴（`BardAiRotationEntry.RefreshTimeline`）。测试：`AdapterMapsWindowsAndSupportsTheCombinedTimelineClock`、`AdapterMapsTargetsAndDotBlacklistWithoutInventingBinding`、`TimelineClockPrefersCombatElapsedButFallsBackToElapsedWithoutATimeline`、`RotationEntryProjectsTheHostTimelineIntoThePolicy`（`BardTimelineWiringTests`）。
