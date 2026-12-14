# AEAssist4.Simulation — 模拟战斗世界

纯库，无 `OutputPath`，零 Dalamud/Lumina 引用。唯一持有模拟环境可变战斗状态：虚拟时钟推进状态，经 `ICombatFrameSnapshotSource` 回填帧，经 `IMemApiAction` 应答动作机制。引用 Core、Contracts 与 `AEAssist4.Jobs`；默认从只读 `JobCatalog` 解析职业数据与钩子。`SimulatedCombatWorld(JobId, IJobWorld)` 只在当前实例覆盖指定职业；每个世界独立创建量谱模型。详见 [fixture 指南](../../docs/combat-routine-simulator-fixtures.md)。

## 目录与直属类型

| 子目录 | 职责 |
|---|---|
| `Profiles/` | 机制 profile 证据：`MechanicsEvidence`、`MechanicsUnresolved` |
| `Schedules/` | Boss 时间轴模型与 JSON：`FightScheduleFile` 及 `lindwurm`/`m1s`/`m2s`/`m3s`/`m4s1`/`m4s2` |

直属 `.cs` 顶层类型：
- 世界与时基：`SimulatedCombatWorld`（`sealed partial`）、`VirtualClock`、`SimEntity`、`SimulatedPlayer`、`SimObjectKind`、`StatusRuntime`、`QueuedFire`、`QueueBlocker`、`DiagnosticDamageEvent`、`DiagnosticStatusEvent`、`DiagnosticStatusChange`、`ProfileFingerprint`
- 事件：`WorldEvent`、`WorldEventKind`、`WorldEventQueue`
- 属性与队伍：`SimulatedCombatStats`、`SimulatedHitRates`、`SimulatedPartySpec`、`SimulatedSupportWindow`
- 阶段与时间轴：`FightPhase`、`FightPhaseTrigger`、`FightPhaseTriggerKind`、`FightPhaseScript`、`FightPhaseGraph`、`FightSchedule`、`FightSegment`、`FightWindow`、`FightSchedules`、`FightScheduleLayout`、`TargetKeyframe`、`WorldTimelineTarget`

动作规格（`SimulatedActionSpec`）、量谱（`JobGaugeModel`）、状态/proc（`SimulatedAppliedStatus`、`SimulatedProcScript`、`SimulatedStatusProcChannel`）与钩子（`IJobSimulationHooks`）定义在 `AEAssist4.Jobs`。

## 推进、事件队列与动态扩容

- `Advance(deltaMs)` 是唯一时间演化入口，负值抛异常（`SimulatedCombatWorld.Advance`）；`AdvanceToNextEvent` / `AdvanceToNextStop` 按离散事件点停驻（`SimulatedCombatWorld.Events` 部分类）。
- 推进按切点（目标时刻 / 下一事件 / 最早排队出手）分段：先线性结算再批处理该时刻事件，整批完后调 `FireDueQueued`（`SimulatedCombatWorld.AdvanceUntil`）。
- `AdvanceCore` 顺序：时钟 → `CombatElapsedMs`（仅 `IsInCombat`）→ 倒计时（归零停 0）→ 队伍 → 时间轴 → 复唱 → 动画锁 → 咏唱 → 状态 → `FinalizeTimelineTargets` → 量谱 → 道具复唱（`SimulatedCombatWorld.AdvanceCore`）。
- `WorldEventQueue` 全序 `(TimeMs, Kind, SourceOrdinal, Sequence)`（`WorldEventQueue.Compare`），满足 `EmittedEvents == ConsumedEvents + PendingEvents`（`SimulatedCombatWorld` 事件计数器）。不读墙钟、不并行；随机数仅走 `SimulatedProcSampler`。
- 动态扩容与诊断开关：
  - `WorldEventQueue` 初始 `InitialEventCapacity`（`1024`），倍增至上限 `EventCapacity`（`32768`），满抛异常（`WorldEventQueue.Push`）。
  - `_landings` 初始 `InitialLandingCapacity`（`256`），倍增至 `EventCapacity`（`SimulatedCombatWorld.ScheduleStatusLanding`）。
  - `_damageLog` 初始 `64`、上限 `MaxDamageLogEntries`（`65_536`，满截前 1/4）；`RecordDiagnostics` 默认 `true`，置 `false` 关闭 `_damageLog`/`UseLog`/`QueuedFires` 追加（`SimulatedCombatWorld.DealDamage`）。

## 帧回填与定长表

- 零分配热路径：实体（`EntityCapacity = 256`）、队伍（`PartyCapacity = 8`）、状态（`StatusCapacity = 512`）、技能表（`SpecCapacity = 128`）、复唱组（`RecastCapacity = 64`）用预分配定长数组 + `Span` 回填（`SimulatedCombatWorld` 容量常量）。
- `FixedTable` 算法用 `where TKeySelector : struct, IKeySelector<T, TKey>` 让 JIT 特化内联，零委托零装箱，满表抛异常（`SimulatedCombatWorld.FixedTable` 部分类）。
- `SourceLoss` 整体报不可用：`ReadPlayer()` 返回 `null`，`TryCopy*` 返回 `false` 且 `count = 0`，`CopyEvents` 报 `Unavailable`（`SimulatedCombatWorld` 帧回填方法）。玩家实体在 `TryCopyEntities` 中以 `_player` 对齐 `DataId`/`Category`。

## 动作、复唱口径与真机落差

- 技能表由 setup 按 `IJobWorld.ActionsForLevel` 声明；表外动作不可用（`IsReady` 为 `false`、冷却 `+∞`），提交失败不改字段并写 `LastFailureActionId`/`LastFailureReason`。
- **复唱口径**：`RecastState` 与 `Framework/MemApi/AGENTS.md` 资源条语义一致：`TotalMs = PerChargeMs * MaxCharges`，消耗一层扣 `PerChargeMs`，`ReadyInMs = max(0, PerChargeMs - ElapsedMs)`，`NextChargeInMs` 满层为 0、刚消耗等满一整轮。
- **与真机落差**：
  1. `IsUnlocked` 与 `IsLevelEnough` 同源（表内存在 + `EffectivePlayerLevel >= spec.Level`），区别于真机双独立读数（`SimulatedCombatWorld.IsUnlocked`/`IsLevelEnough`）。
  2. `PutOnRecast` / `PutItemOnRecast` 仅在 setup 铺状态不写历史（`ActionRequests`/动作序号/`LastActionId`/待投递事件不动），历史查询不可见（`SimulatedCombatWorld.PutOnRecast`/`PutItemOnRecast`）。
- 提交与读条结算：单槽队列 `ReadActionQueue` 与 `CanQueueGcd` 对齐 `MemApiAction`；瞬发动作在提交时刻即时结算，非瞬发咏唱在 `CastComplete` 时刻结算（扣 MP、`GaugeEffects`、捕获 DoT 快照并以 `StatusLandDelayMs = 300` 入队状态、`_gaugeRules`、直伤与 AoE、连击、`ApplyAfterAction`、推进动作序号并施加 `PostCastAnimationLockMs = 100` 读条税），滑步窗口（`SlidecastWindowMs = 500`）外移动、锁行动、死亡或目标失效均打断咏唱（`SimulatedCombatWorld.TryUseActionCore`/`SettleActionEffects`）。
- 职业钩子与自管量谱：`IJobSimulationHooks` 经只读/受控适配器（`HookWorldViewAdapter`/`HookWorldMutatorAdapter`）介入条件、复唱与结算后回调（`ResolveJobTiming` 解析职业时序），未声明时零开销；自定义量谱槽经 `TryReadCustomGaugeField`/`TryWriteCustomGaugeField` 读写并按 `CustomGaugeFields` 校验边界。

## 队伍、时间轴、空集合与不模拟边界

- 队伍：`SimulatedPartySpec` 分记 `PartyDamage`/`PartyBaseDamage`/`PartyBuffDamage`；支援窗 `PartySupportActive` 锚定 `CombatElapsedMs`（`SupportWindows` 非空走绝对时刻表，否则周期窗，`SimulatedCombatWorld.PartySupportActive`）。
- 时间轴与 AoE：`FightSchedule` 四标志正交（`Untargetable`/`Invulnerable`/`ActionLocked`/`PlayerDead`），累计 `ForcedIdleMs`/`InvulnerableMs`/`UntargetableMs` 与复活后 30 秒恢复窗（`RecoveryWindowMs = 30_000`，`SimulatedCombatWorld` 时间轴属性与 `InRecoveryWindow`）；`AoeRadiusYalms > 0` 触发范围直伤（`DealAoeSplash`）、可选扇形与范围状态（`IsAoeSplashTarget`/`CopyActionStatusHosts`）。
- **空集合含义**：未调 `SetEnemyList` 时敌对列表默认取“在场 + `IsHostile` + 未死”；`SetEnemyList([])` 显式覆盖为**无敌人**，`Reset` 恢复默认（`TryCopyEnemyList`/`SetEnemyList`/`SetEnemyListEntries`）。`DeclareLineOfSightBlocked` 使 `CheckActionRange` 报 `LineOfSightBlocked`。
- **不模拟范围**：不做伤害减伤公式、不将 ledger 伤害扣入 HP、不内嵌职业静态数据/上界、不模拟队友技能循环、不接触游戏内存与 Dalamud 运行时。

## 验证

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class AEAssist4.CombatRoutine.Tests.SimulatedCombatWorldCoreTests
# 或手动（agent 沙箱内用 dotnet <dll> 而非 .exe）：
dotnet build test/AEAssist4.Simulation -c Debug -p:Platform=x64
dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -noColor -class AEAssist4.CombatRoutine.Tests.SimulatedCombatWorldCoreTests
```
