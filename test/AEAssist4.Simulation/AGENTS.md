# AEAssist4.Simulation — 模拟战斗世界

纯库：唯一持有可变战斗状态的地方。时间由虚拟时钟推进，帧按 `ICombatFrameSnapshotSource` 回填，动作机制按 `IMemApiAction` 回答。引用 Core、Contracts 与职业包契约（动作规格与量谱类型的身份只在那里）；Dalamud/Lumina 以 `Private=false` 提供对象层形状，无 `OutputPath`。职业数据经 `JobPackRegistry` 提供，未注册包的职业量谱为空。机制见[fixture 指南](../../docs/combat-routine-simulator-fixtures.md)。

## 目录结构

- `Profiles/` 机制 profile 的 JSON 与证据类型（`MechanicsEvidence` / `MechanicsUnresolved` / `ProfileNotCalibratedException`）；契约与哈希在 `AEAssist4.CombatRoutine.Training.Profiles`，不改数值。
- `Schedules/` boss 时间轴（`FightScheduleFile` + 一 boss 一份 JSON），宿主调 `FightSchedules.LoadDirectory` 注册进 `Resolve`。
- 直属类型：
  - 世界与时基：`SimulatedCombatWorld`（`sealed partial`）、`VirtualClock`、`SimEntity`、`SimulatedPlayer`、`StatusRuntime`、`QueuedFire`、`QueueBlocker`、`DiagnosticDamageEvent`
  - 事件队列：`WorldEvent`、`WorldEventKind`、`WorldEventQueue`（`SimulatedCombatWorld.Events.cs`）
  - 技能表：`SimulatedActionSpec`、`SimulatedActionKind`、`SimulatedActionCondition`、`SimulatedConditionKind`
  - 量谱：`JobGaugeModel`、`GaugeTimeScope`、`SimulatedGaugeField`、`SimulatedGaugeFieldId`、`SimulatedGaugeEffect`、`SimulatedGaugeEffectKind`、`SimulatedGaugeRule`
  - 状态与 proc：`SimulatedAppliedStatus`、`SimulatedStatusSide`、`SimulatedProcScript`、`SimulatedProcEvidence`、`SimulatedProcKind`、`SimulatedProcSampler`、`SimulatedProcSource`、`DiagnosticStatusEvent`（只读状态轴的事件）、`DiagnosticStatusChange`
  - 伤害与威力：`SimulatedCombatStats`、`SimulatedHitRates`、`SimulatedRateModifier`、`SimulatedDamageModifier`、`SimulatedDamageSide`、`SimulatedPotencyScaling`、`SimulatedPotencyTier`、`SimulatedLinearPotencyScaling`、`SimulatedHitScaling`、`SimulatedHitTier`
  - 阶段、队伍与时间轴：`FightPhase`、`FightPhaseTrigger`、`FightPhaseTriggerKind`、`FightPhaseScript`、`FightPhaseGraph`、`FightPhaseExpansion`、`FightPhaseResolution`、`FightSchedule`、`FightSegment`、`FightWindow`、`FightSchedules`、`WorldTimelineTarget`、`SimulatedPartySpec`
  - 对象层：`WorldObjects`、`WorldObjectReader`、`WorldObjectFacts`、`WorldGameObject`、`WorldCharacter`、`WorldPlayerCharacter`、`WorldBattleChara`、`WorldPartyMember`、`WorldCustomizeData`

## 推进与时间

- `Advance` 是唯一演化入口，但不定步长：结算到「目标时刻 / 下一事件 / 最早入队出手」最早者，再成批处理该时刻事件（`SimulatedCombatWorld.Events.cs`）。批内顺序：时钟 → 队伍 → 时间轴窗口与目标生命周期 → 复唱 → 动画锁 → 咏唱 → 状态剩余 → 目标消失收尾 → 量谱 → 道具复唱（`SimulatedCombatWorld.Time.cs`）；**批内不求值、不出手**，整批完才 `FireDueQueued` 一次。
- 事件总序 `WorldEventKind`：时刻 → 种类序 → 来源序号 → 发射序号，全序不依赖遍历；`EmittedEvents == ConsumedEvents + PendingEvents` 恒等。`Advance(delta)` 即 `AdvanceUntil(now + delta)`，`AdvanceToNextEvent` 供宿主在事件点求值。
- `CombatElapsedMs` 只在 `IsInCombat` 时累加，倒计时归零后停在 0；帧里 `EncounterSnapshot.CombatElapsedMs` 无 schedule 时保持 setup 静态值，装上后 = 本场推进。
- 不读墙钟、不并行，负 delta 抛；随机数只许经 `SimulatedProcSampler` 取。世界只有一份时基（`Clock`），宿主用它换掉 `IClock` 单例。

## 帧回填

- 零分配：`Span` + 预分配数组，不新建集合、不装箱、不拼串；帧分区与实时读取必须同一份读数（至少 `DataId` 与分类）。
- `SourceLoss` 整体报不可用：`ReadPlayer()` null、`TryCopy*` false 且 `count = 0`、`CopyEvents` 报 `Unavailable`，不填乐观默认值。
- 对象层是视图不是快照：只持 `(世界, objectId)`，现读不缓存；没有的事实报默认值（`Address` 0 即不可用），`StatusList` 抛；`ResolvedId` null 与 `PositiveInfinity` 表示未声明。

## 动作、提交与 ledger

- 技能表由 setup 声明（`BardActionTable.BardDefaults`、各包 `World.ActionsForLevel`）；表外动作不可用（就绪 false、`+∞`、提交失败带 id）。有效等级由玩家与遭遇分区提供。
- 两个 id：键是 `ActionId`；`CanonicalId` 是等级替换后的形态，`ReplacementInto` 是多步替换边，都受 `ReplacementMinLevel` 门控（0 = 无条件）。
- 默认 `GcdRecastMs = 2500`、`DefaultAnimationLockMs = 600`（`SimulatedActionTiming`）。提交失败一律"一个字段都不改 + 带原因"，`LastFailureActionId`/`LastFailureReason` 供面板读。
- 复唱：`Total` = 单次 × 满层，用掉一层扣单次、不清零；"还要多久" = `max(0, 单次 − Elapsed)`；每用掉一层按此刻速度重写 `PerChargeMs`/`TotalMs`。战技可另声明独立复唱与 `UsesAdditionalGlobalCooldown`，可用时间取两组较大者。
- `Reset` 清声明、复唱、状态、量谱、动画锁、咏唱、待投递事件、队伍与时间轴，只留动作序号；中间态（`PutOnRecast`/`PutItemOnRecast`）只在 setup 阶段。

## 量谱与 proc

- 世界不持量谱状态：量谱在职业包给的 `JobGaugeModel` 实例里，每次 `SetGauge` / `Reset` 都新建（共用会被 `Apply` 串场）。顺序固定：量谱效果 → 状态（含容量预检）→ 累积规则，判定只在 `ConditionMet` 一处。
- 概率独立采样、不走确定性节拍，一次提交里每条状态只裁决一次；状态在 `use + StatusLandDelayMs`（公开常量 300 ms）排进 `WorldEventKind.StatusLand` 离散事件，落地那刻才挂状态/拍 DoT 快照/起算时长，逐发 cast 的资格在 use 时刻捕获进待落地项（见 `docs/combat-routine-simulator-fixtures.md`）。DoT 快照锁增伤与暴击/直击率，跳伤走目标身上的 3 秒全局时钟（相位 `_dotTickPhaseMs`），每条 DoT 各有自己的 `DotTick` 事件。

## 队伍与时间轴

- `SimulatedPartySpec`：队友 DPS = `DpsRatio × ReferencePlayerDps`，120 秒周期内 `[5s,30s)` ×2；玩家支援窗 `[5s,25s)` ×1.15 只乘玩家伤害；`SupportWindows` 非空时按绝对时刻表判（`party-follow`），表进 `ProfileFingerprint`（`profile-v2`）。三份 ledger 分开：`PartyDamage`、`PartyBaseDamage`、`PartyBuffDamage`。
- `FightSchedule` 四个标志正交：`Untargetable`、`Invulnerable`、`ActionLocked`、`PlayerDead`（清自身状态与量谱，不动复唱）。累计 `ForcedIdleMs` 与 `InvulnerableMs`；复活边起 30 秒记 `PostResurrectionPotency`/`PostResurrectionGcds`。
- `Timeline.Targets` 由 `Advance` 落地：`spawnMs` 出现、`despawnMs` 消失，`targetable` 空 = 整段存活期可选中，全局 `Untargetable` 压在所有目标之上；目标消失移除其全部状态并清掉当前目标。优先按 `dataId` 绑已铺实体，找不到才新建（object id 从 `0x40000000` 起）；`WorldTimelineTarget` 只读投影。
- `Timeline.DotBlacklist` 按 `dataId` 在提交路径拒绝挂 DoT（`TargetResolutionFailed`），自身 buff 与纯 debuff 例外。同一时刻最多 2 个可选中 `focus`。
- 站位表与 AoE：`FightScheduleLayout`（JSON 字段 `layout`）按关键帧给时间轴目标落位，`dummyHost` 认领训练假人（dataId 1）不另建实体；`AoeRadiusYalms > 0` 时主目标以外的敌对存活实体按同一威力结算（`DealAoeSplash`），`AoeConeHalfAngleRadians > 0` 改扇形，`AoeAppliesTargetStatuses` 把目标侧状态同步给其余命中敌人；单体动作半径 0。

## 明确不模拟

- 不做伤害公式、不把 ledger 伤害扣进 HP：血量只按场景声明增减；静态数据不进世界，不出现职业数值上界。队友的真实技能与目标选择不模拟，只有一条 DPS 曲线。
- 不读 Dalamud 实现与游戏内存；射程按 `distance <= RangeYalms` 直比（射程 0 的自施技对敌人不判红，`TargetCompatibility` 必须照真机语义声明）。
- 敌对列表（`SimulatedCombatWorld.EnemyList.cs`）默认由"在场 + `IsHostile` + 未死"推出；`SetEnemyList` 是显式覆盖（空数组 = 没有敌人），`Reset` 清回默认。`DeclareLineOfSightBlocked` 让 `CheckActionRange` 报与真机相同的 `LineOfSightBlocked`。

## 验证

`dotnet build test/AEAssist4.Simulation`；改这里跑一次 `--bard-smoke`，`Framework update ... threw`、`OnUpdateFrame error` 都为 0。测试：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~Simulated"`。
