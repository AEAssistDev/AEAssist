# AEAssist4.Simulation — 模拟战斗世界

纯库：唯一持有可变战斗状态的地方。时间由虚拟时钟推进，帧按 `ICombatFrameSnapshotSource` 回填，动作机制按 `IMemApiAction` 回答。引用 Core、Contracts 与职业包契约；Dalamud/Lumina 仅以 `Private=false` 提供对象层形状，无 `OutputPath`。职业数据（动作表 / 量谱 / DoT / 威力口径）由职业包经 `JobPackRegistry` 提供，未注册包的职业量谱为空。机制细节（威力分表、尾声、降级表、场景清单）见[fixture 指南](../../docs/combat-routine-simulator-fixtures.md)。

## 目录结构

- 职业包契约经 `AEAssist4.JobPack.Contracts` 引用：动作规格与量谱模型只在这里有类型身份，世界本身不认职业。
- `Profiles/` 机制 profile 的 JSON 与证据类型（`MechanicsEvidence` / `MechanicsUnresolved` / `ProfileNotCalibratedException`）；契约与哈希在 `AEAssist4.CombatRoutine.Training.Profiles`，不进世界、不改机制数值。
- `Schedules/` boss 时间轴（`FightScheduleFile` + 一 boss 一份 JSON），宿主调 `FightSchedules.LoadDirectory` 注册进 `Resolve`。
- 直属类型：
  - 世界与时基：`SimulatedCombatWorld`（`sealed partial`，按职责分多个 partial 文件）、`VirtualClock`、`SimEntity`、`SimulatedPlayer`、`StatusRuntime`、`QueuedFire`、`QueueBlocker`、`DiagnosticDamageEvent`
  - 事件队列：`WorldEvent`、`WorldEventKind`、`WorldEventQueue`（离散事件时基；`SimulatedCombatWorld.Events.cs`）
  - 技能表：`SimulatedActionSpec`、`SimulatedActionKind`、`SimulatedSkillCondition`、`SimulatedConditionKind`
  - 量谱：`JobGaugeModel`、`GaugeTimeScope`、`SimulatedGaugeField`、`SimulatedGaugeFieldId`、`SimulatedGaugeEffect`、`SimulatedGaugeEffectKind`、`SimulatedGaugeRule`
  - 状态与 proc：`SimulatedAppliedStatus`、`SimulatedStatusSide`、`SimulatedProcScript`、`SimulatedProcEvidence`、`SimulatedProcKind`、`SimulatedProcSampler`、`SimulatedProcSource`、`DiagnosticStatusEvent`（B6 只读状态时间线的事件）、`DiagnosticStatusChange`
  - 伤害与威力：`SimulatedCombatStats`、`SimulatedHitRates`、`SimulatedRateModifier`、`SimulatedDamageModifier`、`SimulatedDamageSide`、`SimulatedPotencyScaling`、`SimulatedPotencyTier`、`SimulatedLinearPotencyScaling`、`SimulatedHitScaling`、`SimulatedHitTier`
  - 阶段、队伍与时间轴：`FightPhase`、`FightPhaseTrigger`、`FightPhaseTriggerKind`、`FightPhaseScript`、`FightPhaseGraph`、`FightPhaseExpansion`、`FightPhaseResolution`、`FightSchedule`、`FightSegment`、`FightWindow`、`FightSchedules`、`WorldTimelineTarget`、`SimulatedPartySpec`
  - 对象层：`WorldObjects`、`WorldObjectReader`、`WorldObjectFacts`、`WorldGameObject`、`WorldCharacter`、`WorldPlayerCharacter`、`WorldBattleChara`、`WorldPartyMember`、`WorldCustomizeData`

## 推进与时间

- `Advance` 是唯一演化入口，但不按固定步长走：它把时间**直接结算到**「目标时刻 / 下一个事件时刻 / 最早入队出手时刻」里最早的那个，再成批处理该时刻的全部事件（`SimulatedCombatWorld.Events.cs`）。批内只结算连续量，顺序固定：时钟/倒计时 → 队伍 → 时间轴窗口与目标生命周期 → 复唱 → 动画锁 → 咏唱 → 状态剩余量 → 目标消失收尾 → 量谱 → 道具复唱（`SimulatedCombatWorld.Time.cs`）；**批内不求值、不出手**，整批处理完才 `FireDueQueued` 出手一次。读时不补算。
- 事件总序 `WorldEventKind`：时刻 → 种类序 → 来源序号 → 发射序号，全序且不依赖容器遍历。`EmittedEvents == ConsumedEvents + PendingEvents` 恒等；`LastBatchEvents` 是只读末批。单步 `Advance(delta)` 只是 `AdvanceUntil(now + delta)` 的便捷写法，`AdvanceToNextEvent` 供宿主在事件点求值。
- `CombatElapsedMs` 只在 `IsInCombat` 时累加，锚"战斗开始"，倒计时归零后停在 0。帧里的 `EncounterSnapshot.CombatElapsedMs` 无 schedule 时保持 setup 静态值，装上后 = 本场推进。
- 不读墙钟、不并行，负 delta 抛。随机数只许经 `SimulatedProcSampler` 取。世界只有一份时基（`Clock`），宿主用它替换 `IClock` 单例。

## 帧回填

- 零分配：`Span` + 预分配数组，不新建集合、不装箱、不拼字符串。帧分区与实时读取必须同一份读数（至少 `DataId` 与分类），否则 `--combat-run` 的实体数会掉一个量级。
- `SourceLoss` 必须整体报不可用：`ReadPlayer()` null、`TryCopy*` false 且 `count = 0`、`CopyEvents` 报 `Unavailable`，不填乐观默认值。
- 对象层是视图不是快照：只持 `(世界, objectId)`，现读不缓存；没有的事实报默认值（`Address` 0 不是可用地址），`StatusList` 明确抛。未声明报"读不到"：`ResolvedId` null、等待 `PositiveInfinity`。

## 动作、提交与 ledger

- 技能表由环境在 setup 时声明（如 `BardActionTable.BardDefaults` / `BardJobPack.World.ActionsForLevel`、`MachinistJobPack.World.ActionsForLevel`）；表外动作不可用（就绪 false、两个"还要多久" `+∞`、提交返回带 id 的失败）。有效等级由玩家与遭遇分区提供，控制技能资格和等级替换；机工的特性充能按场景的有效等级声明。
- 两个 id：键是 `ActionId`；`CanonicalId` 表示等级替换，`ReplacementInto` 是多步替换边，都受升级形态的 `ReplacementMinLevel` 门控（0 = 无条件）。
- 默认 `GcdRecastMs = 2500`、`DefaultAnimationLockMs = 600`（`SimulatedActionTiming`）。提交失败一律"一个字段都不改 + 带原因"，`LastFailureActionId`/`LastFailureReason` 供面板读。
- 复唱：`Total` = 单次 × 满层；用掉一层扣单次，不清零。"还要多久" = `max(0, 单次 − Elapsed)`；"再攒一层" = 满层 0，否则 `单次 − (Elapsed % 单次)`。每用掉一层按此刻动作速度重写 `PerChargeMs`/`TotalMs`，先把 `Elapsed` 夹进新总时长再扣这一发。
- 战技可声明独立复唱和 `UsesAdditionalGlobalCooldown`。可用时间取两组的较大值，公共 GCD 不消耗独立充能，也不会把工具技的冷却写成 GCD 时长。
- `Reset` 清声明、复唱（动作与道具）、状态、量谱、动画锁、咏唱、待投递事件、队伍与时间轴，只保留动作序号。铺中间态（`PutOnRecast`/`PutItemOnRecast`）只在 setup 阶段，事件与序号不动。

## 量谱与 proc

- 世界不持量谱状态：量谱在职业包给出的 `JobGaugeModel` 实例里，每次 `SetGauge` / `Reset` 都新建（共用实例会被 `Apply` 串场）。顺序固定：量谱效果 → 状态（含容量预检）→ 累积规则；判定只有一处 `ConditionMet`，钳位与数值在职业模型。
- 概率一律独立采样，不走确定性节拍，且一次提交里每条状态只裁决一次；`RefreshOnlyGraceMs = 1_900` 是未认证过渡补丁，替换须与因果应用队列同包。四条规则的机制与实测代价见[fixture 指南](../../docs/combat-routine-simulator-fixtures.md#量谱随战斗演化)。
- DoT 快照在施加/刷新那刻锁增伤倍率与暴击/直击率；跳伤仍走目标身上的全局 3 秒时钟（相位 `_dotTickPhaseMs`，刷新不重置），但**每条 DoT 各有自己的 `DotTick` 事件**，落在真实网格时刻而不是某个步进内的批量结算。

## 队伍与时间轴

- `SimulatedPartySpec`：队友 DPS = `DpsRatio × ReferencePlayerDps`，120 秒周期内 `[5s,30s)` ×2；玩家支援窗口 `[5s,25s)` ×1.15 只乘玩家伤害，不乘队友 ledger、不进威力账。**`SupportWindows`（`IReadOnlyList<SimulatedSupportWindow>`，绝对时刻表）非空时支援窗改按表判**（`party-follow`：队友跟着我们解出来的爆发时段走），周期字段不再参与；表进 `ProfileFingerprint`（`profile-v2`）。三份 ledger 分开：`PartyDamage`、`PartyBaseDamage`、`PartyBuffDamage`（训练只加增量）。
- `FightSchedule` 四个标志正交：`Untargetable`（提交报目标不可用）、`Invulnerable`（无伤害事件）、`ActionLocked`、`PlayerDead`（清自身状态与量谱，不动复唱；复活只翻回 `IsDead`）。累计 `ForcedIdleMs`（不可选中 + 锁行动 + 死亡）与 `InvulnerableMs`；复活边起 30 秒记 `PostResurrectionPotency`/`PostResurrectionGcds`。
- `Timeline.Targets` 由世界在 `Advance` 里落地：`spawnMs` 出现、`despawnMs` 消失，`targetable` 空 = 整个存活期可选中、否则只在该区间内，全局 `Untargetable` 压在所有目标之上。目标消失移除其全部状态并清掉当前目标，DoT 在消失点之前跳仍结算、之后不结算。优先按 `dataId` 绑场景已铺实体，找不到才新建（object id 从 `0x40000000` 起）；`WorldTimelineTarget` 是只读投影，不是第二份状态。
- `Timeline.DotBlacklist` 按 `dataId` 在提交路径拒绝挂 DoT（`TargetResolutionFailed`），不是"靠估值压低"；自身 buff 与纯 debuff 不受影响。同一时刻最多 2 个可选中 `focus`，`SetSchedule` 再校验一次（`TimelineSchedule` 也可由代码直接构造）；两个 focus 对称，不做主/副切换。
- 站位表 `FightScheduleLayout`（`FightSchedule.Layout`，JSON 字段 `layout`）：给时间轴目标按关键帧落位（阶梯保持），让 AoE 有"圈住几个"的问题；`dummyHost` 指定的目标认领训练木桩（dataId 1）而不另建实体。站位表只在 Simulation 侧，不进 Contracts（`TimelineTarget` 没有坐标）。
- AoE 溅射：`SimulatedActionSpec.AoeRadiusYalms > 0` 时，主目标之外范围内可选中、敌对、存活的实体各按同一威力逐段结算（`DealAoeSplash`）。默认是主目标位置的圆形；`AoeConeHalfAngleRadians > 0` 时改为玩家朝向主目标的扇形。`AoeAppliesTargetStatuses` 把目标侧状态同步施加给命中的其余敌人，自身状态只施加一次；范围与状态共用 `SimulatedCombatWorld.Aoe.cs` 的判定。单体动作保持半径 0。

## 明确不模拟

- 不做伤害公式、不把 ledger 伤害扣进 HP：血量只按场景声明的量增减，未声明血量的实体不吃伤害。静态数据不进世界，世界不出现具体职业的数值上界。
- 不模拟队友的真实技能与目标选择，队友只有一条 DPS 曲线。
- 不读 Dalamud 实现与游戏内存；射程按 `distance <= RangeYalms` 直比（射程 0 的自施技对敌人不判红，`TargetCompatibility` 必须照真机语义声明）。
- 敌对列表（`SimulatedCombatWorld.EnemyList.cs`）默认由"在场 + `IsHostile` + 未死"的实体推出，时间轴目标因此自动入列；`SetEnemyList` 是显式覆盖（空数组 = 真的没有敌人，与"来源不支持"是两件事），`Reset` 清回默认。
- `DeclareLineOfSightBlocked` 让 `CheckActionRange` 报与真机相同的 `LineOfSightBlocked`；不声明时世界照旧不造视线概念。

## 验证

`dotnet build test/AEAssist4.Simulation`；改这里至少跑一次 `--bard-smoke`，日志里 `Framework update ... threw` 与 `OnUpdateFrame error` 都应为 0。测试走 `dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~Simulated"`。

