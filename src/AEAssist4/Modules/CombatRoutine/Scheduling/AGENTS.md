# Scheduling — ACR 的每帧调度与动作提交

`CombatScheduler` 是唯一提交路径（`Submit`）：采样 → 结算 → 算窗口 → plan → 选意图 → 提交。帧是单一全序：回调同步、无锁；异步/延迟会拆掉全序。

## 本目录顶层类型

- `CombatScheduler` — 帧主循环与编排；协作者包括 `_resolvers` / `_diagnostics` / `_plan` / `_priority` / `_laneRunner` / `_attempts` / `_callbackFrame`。
- `PlanCoordinator` — plan 目录/激活/关闸；`Request` 对刚 `Aborted` 的 plan 500ms 内返回 `Busy`。
- `PriorityRequestFacade` / `ResolverLaneRunner` — 请求队列、命令名、utility；lane 扫描与异常隔离。
- `DamageMarkerTracker` — 在有效副本战斗帧读取特效观察，按在线名单识别伤害标记，清除过期或跨会话标记。
- `IncomingDamageMitigation` — 在在线读条与特效标记中选择团减及自身死刑候选，跟踪提交去重与失败退避。
- `IActionExecutionHost` / `ExecutionHostState` / `FrozenSubmission`（`ActionExecutionHost.cs`）— `Freeze` / `ValidateLive` / `Request`；窗口不在 `ValidateLive` 的职责里。
- `CombatRoutineFrameCoordinator` — 唯一生产 Update owner（优先级 5）：每帧 `ProcessFrameRequests()` → `ProcessFrame(...)`，首帧 `ReloadAll()`。
- `CombatRoutineService` — `ProcessFrame`：重入保护 → 热键采样 → 设置快照发布 → 战斗帧发布 → `RunFrame`（目标选择模块、时间轴）→ `ExecuteFrame`；之后有"opener 激活即自动启用"。战斗帧跳过时照常发布设置快照。
- `ExecutionWindowGates` — `Allows` 由提交与优先级共用；`ValidateLive` 刻意收不到 `ExecutionWindow`。
- `HotbarPressSequence` — 技能请求前触发原生普通热栏动画；确认请求创建了游戏 GCD 队列项后，每 140ms 续播，出手、队列变更或执行门关闭时停止。目标型 GCD 可在复唱结束前约 450ms 进入原生队列；采样与实时校验共用 `IMemApiAction.CanQueueGcd`，保留复唱及充能的实时读数。
- `AttemptLedger` — attempt ledger：GCD 预留有两条释放路径（attempt 转移、周期翻页），另认复唱转好停住 200ms（`GcdQueueMissGraceMs`）；`Summarize` 两半都按当前 GCD 周期过滤。
- `PriorityRequestQueue` / `PlanStateMachine` / `ResolverDirectory` — 选择顺序 lane 升序 → priority 降序 → FIFO → id；`ActivePlan` 纯值、不持有 `CombatScheduler`；`Ensure` 按 lane 稳定排序，声明序即优先级。
- `SchedulerDiagnostics` / `ICombatRoutineService` / `ICombatRoutineHost` / `CombatRoutineSnapshot` / `BoundedHistory` / `FrameView` / `GcdCycleTracker`。
- 裁决记录：`AttemptTransitioned`、`PendingPriorityRequest`、`DebugVerdictRegisters`、`DebugVerdictSnapshot`、`FaultVerdict`、`NoDecisionVerdict`、`PlanBlockVerdict`、`PlanTransitionVerdict`、`RequestRejectedVerdict`、`SubmitFailureVerdict`、`SubmitVerdict`。

## 每帧顺序

`ObserveScope` → `ObservePullWindow` → `TryActivateOpener` → `Settle` → 请求过期 → `CalculateWindow` → 构造包侧帧 → `RunLifecycle` → plan 探测 → 执行门 → `SelectIntent` → `Commit`。结算必须先于决策。

## 优先级

`Forced` → 手动技能 → 宿主 utility → 自动减伤 → 框架共通技能 → 副本技能 → 激活 Plan → `High` → Resolver 链；`Forced` 赢过一切，可按 `InterruptPlan` 当场打断。自动减伤、框架共通技能与副本技能提交时不推进或打断 Plan。框架共通技能可以在无 ACR 时运行，GCD 转动时走常规 oGCD 插槽，GCD 空闲时允许自疗。Resolver 链内 `Always → Gcd → Ogcd`，`Gcd` / `Ogcd` 只在窗口开放时进队列。plan 的 `WeaveTiming.Asap` oGCD 且 `CanSubmitGcd` 为真时让 Resolver 先出招，只顺延一帧；plan 的 oGCD 被窗口挡回而 GCD 进了排队窗口时，本帧继续跑 High/Resolver。

## 战斗相关性 gate 与开怪窗口

Plan/常规 Resolver 在玩家 `InCombat != false`、当前目标 `InCombat == true`、倒计时内、或倒计时归零后的开怪窗口里运行；当前目标由 `FrameQuery.IsCurrentTargetInCombat` 查询，缺失/未知不构成进战信号。`Forced` / utility 不拦，战斗状态 `null` 沿用原放行语义；激活中的 plan 例外（`combatRelevant || State == Active`）。常规 Resolver 尚未开放且无倒计时、无激活中的 plan 时，已注册的 `Pull` resolver 可以通过 GCD 或 oGCD 窗口准备姿态与开怪，由包侧决定条件。倒计时里常规决策队列照常运行，只接受显式标记 `PrePull` 的动作或 `PlanRequest`；进战后不再受预拉限制。开怪窗口只由两种输入打开（倒计时进最后一刻 `PullLeadMs`，或从最后两秒内消失 `PullReacquireMs`），`PullWindowMs` 后自关；中途取消不开窗，换 scope 作废。

倒计时归零前、GCD 剩余为 0 时，预备能力技按策略上限开放插槽；提交复检使用同一份预拉窗口。归零后恢复 GCD 优先，GCD 不可读的剩余哨兵仍关闭两条 lane。起手自动启用调度时经 `RestartForOpener` 保留刚激活的 plan；用户手动重新启用仍清除旧激活态。

## 提交门与 plan 状态

- 提交门只由 `ExecutionWindowGates.Allows` 回答，顺序：关闸 → lane 队列 → 插槽容量 → 插槽时机；plan 用 `min(WeavesThatFit, 3)`，常规用 `AllowedWeaves`。
- 关闸绑定发起它的那次激活：释放条件是"GCD 进排队窗口"或"周期号翻页"之一，且激活仍在进行（`IsCycleClosed`）；被打断不释放（`Interrupt` 只清 `_bound`，不动 `_activePlan` / `State`）。
- 打断的契约是"交回求值"：`Interrupt` 清 `_bound`、`ResetStepBudget`、装回 `_lastIntentKind` / `_lastIntentLane`、清 `_heldCycleThisStep`、`_previousOutcome = Interrupted`；刻意没有"下帧重评"标志。可见性判据是 `ProgressSequence`，不是 `TransitionSequence`，且排除 `ExecuteSelected`。
- attempt 只从 Submitted 转移一次，副作用统一在 `OnAttemptTransition` 按固定顺序做；结算上下文逐帧传入（`_settleAtMs` / `_settleRotation` / `_settleFrame` / `_settleDeliver`），`Stop(rotation, frame)` 不是无参 `Stop()`。
- **"只结算一次"有两层**：`AttemptLedger.Transition` 的 `if (attempt.State != ActionAttemptState.Submitted) return;` 与 `FindMatchingAttempt` 开头的 `attempt.State != ActionAttemptState.Submitted` 过滤各自都能挡住重复结算，**变异只改一层测试不会红**。回归要用新 `SourceSequence` 的确认事件驱动（重发同一 batch 被 `_consumedEvents` 去重挡掉，`Transition` 守卫根本没走到）：`AttemptLedgerTests.ASuccessfulSubmissionIsLinkedToOneAttemptExactlyOnce`（提交边恰好一条 `Submitted`、`SubmittedCount == 1`）与 `CombatSchedulerTests.ASubmissionLinksItsResultToTheOneAttemptItCreated`（`LastResult.AttemptId == Attempts[0].Id`）。
- 包侧回调一律走 `_callbackFrame`，不把 `CombatFrame` 往接口形参上传；帧外入口先 `PackageView(frame)`。
- 异常隔离在边界：resolver → `NoDecision`、plan → `CallbackFault` 中止、`OnUpdate` → 只记诊断；都不许往外冒泡。调试日志全部包在 `_diagnosticsEnabled` 里。

## 调试日志与裁决寄存器

- `ACR no-decision:` 的 `rules={decided}/{evaluated}` 区分规则没跑/都说 no，`stopped={bool}` 区分没人给意图/规则自己叫停。`ACR plan:` 由帧末探测器覆盖全部转移入口，比较五个标量（State / AbortReason / CancellationReason / ActivationId / `ProgressSequence`），`last=` 只报不比较。`ACR frame skip:` 500ms 在前、`LogChangeGate` + 3s 在后；`ACR diag:` 250ms/键。
- 寄存器答"最近一次裁决"，先于门控写；`Sequence` 只在裁决写入时 +1，`FrameSequence` = 帧数 + 时刻；只放值类型，零分配。

## 容易踩的坑

- 倒计时"消失"有两种：归零前一定读到接近 0，取消则停在任意值。`ActivePlan.ObserveCountdown` 按"消失前最后读到多少"判（>1 秒 = 取消），`PlanCoordinator.ObserveCountdown`（排在 `CheckBoundaries` 之前）负责 `Cancel(CountdownCancelled)` 并撤掉 opener 去重，否则重新 `/countdown` 再也激活不了。
- 执行门位置比看起来靠后：`if (!enabled || paused || _stopped) return LastResult;` 之前的步骤与 `LastFrame` 都先发生，`OnUpdate` 不会被调。
- 每帧至多一次动作请求靠 `_submittedThisFrame`：帧头清零，在 `Submit` 里同时作拒绝条件与置位点，别把置位挪到 `host.Request` 之后；`Submit` 里会重算一次窗口。
- `ActivePlan` 是纯值状态机，别让它拿到调度器；`CheckBoundaries` 还要叠加 `IsEligible(frame)`。道具/药水失败一律跳过本步、plan 继续（`FailurePolicy` / `MaxRetries` 不生效）。
- `ResolverDirectory.Ensure` 会在决策路径上抛；`GcdCycleTracker.WrapThresholdMs = 250` 与 `ActionQueueWindowMs = 500` 配套；拆片别破坏零分配。

## 验证

```powershell
dotnet build src/AEAssist4
dotnet test test/AEAssist4.CombatRoutine.Tests
dotnet run --project test/AEAssist4.CombatRoutine.Benchmarks -c Release
```
