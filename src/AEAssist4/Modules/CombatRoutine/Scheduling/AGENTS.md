# Scheduling — ACR 每帧调度与动作提交

`CombatScheduler` 是唯一动作提交路径（`Submit`）：采样 → 结算 → 算窗口 → plan → 选意图 → 提交。单帧全序同步执行、无锁。本目录无直属子目录。

## 本目录顶层类型

- `CombatRoutineFrameCoordinator` — 唯一战斗调度每帧入口（`IFrameworkUpdate`，优先级 5）：`ProcessFrameRequests()` → `ProcessFrame(...)`，首帧触发 `ReloadAll()`。
- `CombatRoutineService` — 4 个 `partial`：`CombatRoutineService.cs`（门面/生命周期/`ProcessFrame`）、`Execution.cs`（命名命令、优先级请求及冻结校验提交）、`Telemetry.cs`（跳帧/量谱诊断、异常折叠、心跳与门控重置）、`Timeline.cs`（时间轴切换与派发门面）。
- `TimelineSessionCoordinator` — 场景/ACR 候选发现、外部轴加载、异步 Roslyn 脚本编译协调、战后复盘与爆发暂缓控制。
- `CombatScheduler` — 帧决策编排主循环（含 `DecisionSource`）。
- `PlanCoordinator` / `ActivePlan`（`PlanStateMachine.cs`）— plan 目录/激活/关闸；刚 `Aborted` 的同 key plan 在 `500ms`（`PlanCoordinator.ReRequestAfterAbortCooldownMs`）内再请求返回 `Busy`。`ActivePlan` 为纯值状态机，不持有 `CombatScheduler`。
- `PriorityRequestFacade` / `PriorityRequestQueue`（含 `PendingPriorityRequest`）/ `ResolverDirectory` / `ResolverLaneRunner` — 请求队列（lane 升序 → priority 降序 → FIFO → id）、lane 稳定排序扫描与异常隔离。
- `IActionExecutionHost` / `IManualActionExecutionHost` / `ExecutionHostState` / `FrozenSubmission`（`ActionExecutionHost.cs`）— `Freeze` / `ValidateLive` / `Request`；窗口判定归 `ExecutionWindowGates`。
- `ExecutionWindowGates` — 提交与优先级共用的窗口闸门。
- `CombatActionToggleGate` — 按目录标记与爆发药类型执行 `BurstDisabled` 与进攻性 `AoeDisabled` 门控。
- `ManualActionQueue` — 热栏手动技能短期插队队列（容量 4），等待期不阻断另一条 lane 与常规循环。
- `HotbarPressSequence` — 请求前播原生热栏动画，入 GCD 队列后每 `140ms`（`HotbarPressSequence.PulseIntervalMs`）续播至出手/变更/关门；与采样共用 `IMemApiAction.CanQueueGcd`。
- `DamageMarkerTracker` / `IncomingDamageMitigation` — 基于在线名单、时间轴事件与敌方读条识别伤害标记及团伤/死刑减伤候选并做去重与退避。
- `AttemptLedger`（含 `SourceSequenceWindow`）/ `GcdCycleTracker` — attempt 生命周期与 GCD 周期追踪（`GcdCycleTracker.WrapThresholdMs = 250`；队列未命中宽限 `AttemptLedger.GcdQueueMissGraceMs = 200`）。
- `BossModRebornIpc` — `DutyState.InProgress` 非 PvP 帧读 `BossMod.Movement.IsMoving`、`BossMod.Hints`（`MaxCastTime`、`ForceCancelCastMechanic*`、`SpecialModeType/In`、`Next*DamageIn`/`NextKnockbackIn`）与 `BossMod.Timeline`（`NextRaidwideIn`/`NextTankbusterIn`/`NextKnockbackIn`），仅持 `ICallGateSubscriber`。
- `CombatRoutineIpcProvider` / `MeleePositionalAdvisor` — 暴露 `AEAssist4.AutorotationActive`/`GetDesiredPositional`/`DesiredPositionalChanged`/`TriggerNoCasting`/`EndNoCasting`；`MeleePositionalAdvisor` 过滤 `IsOmnidirectional` 目标，按已决策 GCD → `"melee.desired_positional"` → 状态/量谱前瞻输出身位。
- `ICombatRoutineService` / `CombatRoutineOverviewState`（零分配概览摘要）/ `ICombatRoutineHost` / `CombatRoutineSnapshot` / `SchedulerDiagnostics` / `BoundedHistory` / `FrameView`（共享同帧 128 容量 `FrameRangeCheckCache`）/ `DebugVerdicts.cs`（`DebugVerdictRegisters`、`DebugVerdictSnapshot` 及各 `*Verdict`）。

## 每帧顺序与优先级

- `CombatRoutineService.ProcessFrame`：重入保护 → 热键采样 → 设置快照发布（跳帧也发布）→ 战斗帧发布 → `RunFrame`（目标选择、时间轴）→ `ExecuteFrame`。
- `ExecuteFrame`：`ObserveScope` → `ObservePullWindow` → `TryActivateOpener` → `Settle` → 请求过期 → `CalculateWindow` → 构造包侧帧 → `RunLifecycle` → plan 探测 → 执行门 → `SelectIntent` → `Commit`。结算先于决策。
- 决策优先级：`Forced` → 手动热栏技能 → 宿主 utility → 自动减伤 → 框架共通技能 → 自动盾姿 → 副本技能 → 激活 Plan → `High` → Resolver 链（`Always → Gcd → Ogcd`）。
- `Forced` 可按 `InterruptPlan` 打断激活 plan；上层抢占经 `ActivePlan.CheckStepTimeout(..., preempted: true)` 暂停扣除步骤预算；减伤、框架共通、盾姿与副本技能不推进也不打断 plan（框架技能对声明 `"auto-interrupt"`/`"esuna"` 的 ACR 让权，共通与盾姿可无 ACR 运行，盾姿允许倒计时提交）。
- plan 的 `WeaveTiming.Asap` oGCD 在 `CanSubmitGcd` 为真时顺延一帧让位 GCD；plan 的 oGCD 被挡且 GCD 进排队窗时继续走 `High`/Resolver。

## 战斗相关性 Gate 与开怪窗口

- Plan 与常规 Resolver 在玩家 `InCombat != false`、当前目标 `InCombat == true`（`FrameQuery.IsCurrentTargetInCombat`）、倒计时中或开怪窗口内开放。`Forced`、`High` 与宿主 `utility` 不拦；激活中 plan 满足 `combatRelevant || State == Active` 即运行。
- 上述条件均不满足且无激活 plan 时先跑 `Pull`；未决策且主动攻击开启并选中有效敌人时按窗口跑 `Always → Gcd → Ogcd`（`IsProactiveAttack` 为真，不改真实进战计时、不开爆发/用药、不换目标；默认关闭，仅放行非攻击准备动作及迷宫道中坦克 `DungeonTrash` 拉怪动作并经冻结后复核）。倒计时内常规队列仅接受 `PrePull` 或 `PlanRequest`；归零前 GCD 剩余为 0 时按上限开放预备插槽。
- 开怪窗口由倒计时进入 `CombatScheduler.PullLeadMs`（`250ms`）或从 `CombatScheduler.PullReacquireMs`（`2000ms`）内消失打开，持续 `CombatScheduler.PullWindowMs`（`3000ms`）自关，中途取消不开窗，换 scope 作废。

## 提交门、Plan 状态与单次结算

- 提交门走 `ExecutionWindowGates.Allows`（减伤、框架共通技能与副本技能走 `AllowsFrameworkAction`）：关闸 → lane 队列 → 插槽容量（plan 取 `min(WeavesThatFit, 3)`，常规取 `AllowedWeaves`）→ 插槽时机。
- 关闸绑定发起激活，释放条件为“GCD 进排队窗口”或“周期号翻页”且激活仍在进行（`IsCycleClosed`）；`Interrupt` 只清 `_bound`、重置步预算并置 `Interrupted`，不释放关闸。可见性判据为 `ProgressSequence`。
- attempt 从 `Submitted` 只转移一次并只写单条终态 `ExecutionHistoryEntry`，副作用统一在 `OnAttemptTransition` 执行。`AttemptLedger.Transition` 与 `FindMatchingAttempt` 双层拦截重复结算（`AttemptLedgerTests.ASuccessfulSubmissionIsLinkedToOneAttemptExactlyOnce`、`CombatSchedulerTests.ASubmissionLinksItsResultToTheOneAttemptItCreated`）。
- 包侧回调经 `_callbackFrame` 传入；异常在边界隔离（resolver → `NoDecision`，plan → `CallbackFault` 中止，`OnUpdate` → 记诊断）。

## 调试日志与裁决寄存器

- `ACR no-decision:` 区分无规则/全拒/主动停；`ACR plan:` 帧末按五标量差分记录全部转移；`ACR frame skip:` 500ms + `LogChangeGate` 3s；`ACR diag:` 250ms/键。
- `DebugVerdictRegisters` 先于日志门控写入最近裁决，值类型零分配，`Sequence` 仅在裁决写入时递增。

## 失败模式

- 倒计时消失：脱战中途取消停在 >1s。`PlanCoordinator.ObserveCountdown`（先于 `CheckBoundaries`）在 `Countdown` 激活或含 `CountdownOffsetMs` 步骤期间全程观测，取消时 `Cancel(CountdownCancelled)` 并清除 opener 去重。
- 执行门在 `LastFrame` 写入后返回：暂停/禁用/停止时不调 `OnUpdate`，前置 scope/帧观测仍执行。
- `_submittedThisFrame` 在 `Submit` 入口置位并重算窗口，保证每帧至多提交一次；道具/药水失败一律跳过本步继续 plan，不触发 `FailurePolicy`/`MaxRetries`。

## 验证

```powershell
dotnet build src/AEAssist4 -c Debug -p:Platform=x64
dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor
```
