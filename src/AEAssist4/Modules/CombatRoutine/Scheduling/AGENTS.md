# Scheduling — ACR 每帧调度与动作提交

`CombatScheduler` 是唯一动作提交路径（`Submit`）：采样 → 结算 → 算窗口 → plan → 选意图 → 提交。单帧全序同步执行、无锁。本目录无直属子目录。

## 本目录顶层类型

- `CombatRoutineFrameCoordinator` — 唯一战斗调度每帧入口（`IFrameworkUpdate`，优先级 5）：每帧执行 `ProcessFrameRequests()` → `ProcessFrame(...)`，首帧触发 `ReloadAll()`。
- `CombatRoutineService` — 拆为 4 个 `partial` 文件：`CombatRoutineService.cs`（门面/生命周期/`ProcessFrame` 主流程）、`CombatRoutineService.Execution.cs`（外部请求、命名命令、优先级请求及 `IActionExecutionHost`/`IManualActionExecutionHost` 冻结校验提交）、`CombatRoutineService.Telemetry.cs`（跳帧/量谱诊断、异常折叠、心跳与门控重置）、`CombatRoutineService.Timeline.cs`（时间轴发现、切换、发布与触发派发）。
- `CombatScheduler` — 帧决策编排主循环（含 `DecisionSource`）。
- `PlanCoordinator` / `ActivePlan`（`PlanStateMachine.cs`）— plan 目录/激活/关闸；刚 `Aborted` 的同 key plan 在 `500ms`（`PlanCoordinator.ReRequestAfterAbortCooldownMs`）内再请求返回 `Busy`。`ActivePlan` 为纯值状态机，不持有 `CombatScheduler`。
- `PriorityRequestFacade` / `PriorityRequestQueue`（含 `PendingPriorityRequest`）/ `ResolverDirectory` / `ResolverLaneRunner` — 请求队列（lane 升序 → priority 降序 → FIFO → id）、lane 稳定排序扫描与异常隔离。
- `IActionExecutionHost` / `IManualActionExecutionHost` / `ExecutionHostState` / `FrozenSubmission`（`ActionExecutionHost.cs`）— `Freeze` / `ValidateLive` / `Request`；窗口判定归 `ExecutionWindowGates`，不在 `ValidateLive`。
- `ExecutionWindowGates` — 提交与优先级共用的窗口闸门。
- `CombatActionToggleGate` — 按目录标记与爆发药类型执行爆发禁用（`BurstDisabled`）与进攻性 AoE 禁用（`AoeDisabled`）门控。
- `ManualActionQueue` — 热栏手动技能短期插队队列（容量 4），等待期间允许另一条 lane 与常规循环继续。
- `HotbarPressSequence` — 请求前播原生热栏动画，确认入游戏 GCD 队列后每 `140ms`（`HotbarPressSequence.PulseIntervalMs`）续播至出手/变更/关门；与采样共用 `IMemApiAction.CanQueueGcd`。
- `DamageMarkerTracker` / `IncomingDamageMitigation` — 基于在线名单识别伤害标记与敌方读条，选择团减与自身死刑减伤候选并做去重/退避。
- `AttemptLedger`（含 `SourceSequenceWindow`）/ `GcdCycleTracker` — attempt 生命周期与 GCD 周期追踪（`GcdCycleTracker.WrapThresholdMs = 250`；GCD 队列未命中宽限 `AttemptLedger.GcdQueueMissGraceMs = 200`）。
- `BossModRebornIpc`（`BossModRebornIpc.cs`）— 在 `DutyState.InProgress` 非 PvP 帧经 Dalamud IPC 读取 `BossModReborn` 移动（`BossMod.Movement.IsMoving`）、最大读条时间（`BossMod.Hints.MaxCastTime`）、强断读条提示（`BossMod.Hints.ForceCancelCastMechanic` / `BossMod.Hints.ForceCancelCastMechanicAI`）、特殊机制停手与关平 A 提示（`BossMod.Hints.SpecialModeType` / `BossMod.Hints.SpecialModeIn`，热病 `Pyretic` 临近 ≤1s 或生效期间）及全屏/死刑/击退倒计时（`BossMod.Timeline.NextRaidwideIn` / `NextTankbusterIn` / `NextKnockbackIn`、`BossMod.Hints.NextRaidwideDamageIn` / `NextTankbusterDamageIn` / `NextKnockbackIn`），仅保留 `ICallGateSubscriber` 句柄、不跨帧缓存预测。
- `CombatRoutineIpcProvider` / `MeleePositionalAdvisor` — 向外部插件（如 `BossModReborn`）暴露 `AEAssist4.AutorotationActive`、`AEAssist4.GetDesiredPositional`、`AEAssist4.DesiredPositionalChanged`、`AEAssist4.TriggerNoCasting` 与 `AEAssist4.EndNoCasting` 双向 IPC 通道；`MeleePositionalAdvisor` 先采用当前 GCD 周期已决策动作的精确身位，否则基于连击/状态/量谱零分配前瞻近战下一跳身位。
- `ICombatRoutineService` / `ICombatRoutineHost` / `CombatRoutineSnapshot` / `SchedulerDiagnostics` / `BoundedHistory` / `FrameView` / `DebugVerdicts.cs`（`DebugVerdictRegisters`、`DebugVerdictSnapshot` 及各类 `*Verdict` 值类型）。

## 每帧顺序与优先级

- `CombatRoutineService.ProcessFrame`：重入保护 → 热键采样 → 设置快照发布（跳帧时也发布）→ 战斗帧发布 → `RunFrame`（目标选择、时间轴）→ `ExecuteFrame`。
- `ExecuteFrame`：`ObserveScope` → `ObservePullWindow` → `TryActivateOpener` → `Settle` → 请求过期 → `CalculateWindow` → 构造包侧帧 → `RunLifecycle` → plan 探测 → 执行门 → `SelectIntent` → `Commit`。结算必须先于决策。
- 决策优先级：`Forced` → 手动热栏技能 → 宿主 utility → 自动减伤 → 框架共通技能 → 副本技能 → 激活 Plan → `High` → Resolver 链（`Always → Gcd → Ogcd`）。
- `Forced` 可按 `InterruptPlan` 打断激活中的 plan；自动减伤、框架共通技能与副本技能提交时不推进也不打断 plan；框架共通技能可在无 ACR 时运行（统一自动盾姿允许在倒计时内提交且遵循调度启用开关）。
- plan 的 `WeaveTiming.Asap` oGCD 且 `CanSubmitGcd` 为真时顺延一帧让 Resolver 先出 GCD；plan 的 oGCD 被窗口挡回而 GCD 进排队窗时，本帧继续走 `High`/Resolver。

## 战斗相关性 Gate 与开怪窗口

- Plan 与常规 Resolver 在以下任一条件开放：玩家 `InCombat != false`、当前目标 `InCombat == true`（`FrameQuery.IsCurrentTargetInCombat`）、倒计时中、或开怪窗口内。`Forced` 与 utility 不拦；激活中 plan 满足 `combatRelevant || State == Active` 即运行。
- 调度运行且上述条件均不满足、无激活 plan 时，先执行 `Pull`，若未决策且主动攻击已开启并选中有效敌人，再按窗口执行 `Always → Gcd → Ogcd`。此时 `IsProactiveAttack` 为真，真实战斗状态与计时不变，不开启爆发或用药，不替换选中目标；坦克道中小怪仍由职业独立授权。宿主「主动攻击」默认关闭，仅放行非攻击的自身或友方准备动作，以及迷宫道中由坦克职业独立授权的 `DungeonTrash` 自动拉怪动作；选择和冻结后都要检查。此开关不影响倒计时或跟随已进战目标参战，也不改变调度状态。倒计时内常规队列仅接受显式 `PrePull` 动作或 `PlanRequest`；倒计时归零前 GCD 剩余为 0 时按策略上限开放预备能力技插槽，归零后恢复 GCD 优先。
- 开怪窗口仅由两种输入打开：倒计时进入 `CombatScheduler.PullLeadMs`（`250ms`），或从 `CombatScheduler.PullReacquireMs`（`2000ms`）内消失；持续 `CombatScheduler.PullWindowMs`（`3000ms`）后自关，中途取消不开窗，换 scope 作废。

## 提交门、Plan 状态与单次结算

- 提交门统一走 `ExecutionWindowGates.Allows`：关闸 → lane 队列 → 插槽容量（plan 取 `min(WeavesThatFit, 3)`，常规取 `AllowedWeaves`）→ 插槽时机。
- 关闸绑定发起它的激活，释放条件为“GCD 进排队窗口”或“周期号翻页”且激活仍在进行（`IsCycleClosed`）；`Interrupt` 只清 `_bound`、重置步预算并置 `_previousOutcome = Interrupted`，不释放关闸也不改 `_activePlan`/`State`。可见性判据是 `ProgressSequence`（排除 `ExecuteSelected`）。
- attempt 从 `Submitted` 只转移一次，副作用统一在 `OnAttemptTransition` 执行。**双层守卫**：`AttemptLedger.Transition` 的状态检查与 `FindMatchingAttempt` 的状态过滤各自都能拦住重复结算；回归须用新 `SourceSequence` 的确认事件驱动（重发同批会被 `_consumedEvents` 拦截），覆盖用例为 `AttemptLedgerTests.ASuccessfulSubmissionIsLinkedToOneAttemptExactlyOnce` 与 `CombatSchedulerTests.ASubmissionLinksItsResultToTheOneAttemptItCreated`。
- 包侧回调一律经 `_callbackFrame` 传入；异常隔离在边界（resolver → `NoDecision`，plan → `CallbackFault` 中止，`OnUpdate` → 记诊断），不向外冒泡。

## 调试日志与裁决寄存器

- `ACR no-decision:` 用 `rules={decided}/{evaluated}` 与 `stopped={bool}` 区分无规则/全拒/主动停；`ACR plan:` 帧末按五标量（State / AbortReason / CancellationReason / ActivationId / `ProgressSequence`）差分覆盖全部转移入口；`ACR frame skip:` 500ms + `LogChangeGate` 3s；`ACR diag:` 250ms/键。
- 裁决寄存器（`DebugVerdictRegisters`）记录最近一次裁决，先于日志门控写入，全值类型零分配；`Sequence` 仅在裁决写入时递增，`FrameSequence` 绑定帧号与时刻。

## 失败模式

- 倒计时消失：归零前读数趋近 0，中途取消停在 >1s。`PlanCoordinator.ObserveCountdown`（须在 `CheckBoundaries` 之前）负责 `Cancel(CountdownCancelled)` 并清除 opener 去重，否则再次 `/countdown` 无法激活。
- 执行门在 `LastFrame` 写入之后才返回：暂停/禁用/停止时不调 `OnUpdate`，但前置 scope/帧观测已执行。
- 每帧至多提交一次由 `_submittedThisFrame` 保证：帧头清零，在 `Submit` 入口同时检查与置位（位于 `host.Request` 之前），且 `Submit` 内部会重算窗口。
- 道具/药水失败一律跳过本步继续 plan，不触发 `FailurePolicy`/`MaxRetries`。

## 验证

```powershell
dotnet build src/AEAssist4 -c Debug -p:Platform=x64
dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor
```
