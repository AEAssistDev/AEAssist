## 1. Contracts And Attempts

- [x] 1.1 固定依赖的当前 Update `CombatFrame`、内嵌 `CombatEventBatch`、RotationSession、publication 和 G2 `InvocationLease` contract；验证 resolver/Plan callback 直接接收当前 frame，且不存在第二套 lease/envelope 或公共 frame 身份。
- [x] 1.2 定义 resolver、intent、window、`ActionAttempt`、Plan、命名调用、utility 和类型化 reason 的公开值 contract；reflection 测试拒绝旧 Slot/Sequence/queue 与任意 action/target API。
- [x] 1.3 实现只在 request 成功后创建的 `Submitted/Confirmed/Rejected/TimedOut/Cancelled` attempt 状态机；transition/history 有界且 exact-once，提交前失败不创建 attempt。
- [x] 1.4 从 `CombatEventBatch` 关联 Submitted attempt，实现最小字段兼容、batch identity 防重复、FIFO 匹配、首个 terminal 事件获胜和 external observation。
- [x] 1.5 实现 declared-to-actual resolution、提交前实时验证和固定 `ErrorCode`；目标解析、最终验证或 request false 时返回 error、记录含 rotation/session/action/target/code 的 warning、停止当前 Update，且不创建 attempt、不 fallback、不自动重试。

## 2. Windows And Resolvers

- [x] 2.1 实现 GCD queue、safe oGCD、indexed weave window 和不可变 weave budget/reservation。
- [x] 2.2 在提交前重新验证 window，并强制每帧最多一次提交；测试 GCD queue、weave 边界、replacement 和逐帧 revalidation。
- [x] 2.3 每次 Update 始终运行 frame/event 采样、Submitted 关联、control 和 diagnostic；实现 `CanSubmitGcd/CanSubmitOgcd` 快速门控，两者均关闭时不调用 Plan Execute、resolver、目标选择或新提交，且不返回 error 或记录 warning。
- [x] 2.4 按开放 lane 只运行可产生对应动作类型的 Plan/resolver；Submitted reservation 默认关闭冲突 lane，直到事件、动画锁观测或 terminal 状态重新开放。测试动画锁期间事件和 timeline 继续推进、GCD queue window 可独立开放、窗口关闭时 package 动作 callback 为零。
- [x] 2.5 事务注册有序 Always/GCD/oGCD resolver，实现 `NoDecision/Execute/StopLane/StopForFrame`。
- [x] 2.6 实现 `Continue/Disable` 异常策略和有界诊断；测试顺序、短路、禁用、重复 key 与 64 resolver profile。

## 3. Plans And Named Inputs

- [x] 3.1 实现 immutable 顺序 `Wait/Execute/Complete` Plan、单 active Plan 和显式 `PlanRequest`，不实现动态 step 或自动激活。
- [x] 3.2 Execute 仅在提交成功后绑定 attempt；提交前失败直接 Abort，已提交 attempt 进入 Rejected/TimedOut/Cancelled 时直接 Abort，不实现上层失败 policy。
- [x] 3.3 实现 NamedPlan 直接提交 `PlanRequest`；NamedCommand 仅返回 `Completed/Rejected/RequestPlan`，不实现 prepare/commit、`ProduceIntent` 或 `Deferred`。
- [x] 3.4 测试 Plan 等待/完成、提交前失败中止、attempt terminal 中止、请求冲突、publication replacement、closing 和 30-step waiting profile；确认 Wait 跨 Update 不被视为动作失败重试。

## 4. Execution And Control

- [x] 4.1 以唯一 execution phase 替换 queue pump，固定 control、sample/batch、correlation、lifecycle、window gate、Plan/resolver、final submit、diagnostic 总序。
- [x] 4.2 保证新 attempt 不消费当前 batch、Submitted 保持确认所有权、lifecycle/transition exact-once 且 callback thread 不调用 package code。
- [x] 4.3 实现 disabled/pause/stop/resume/RotationSession closing；pause 继续 Submitted correlation，stop 取消工作并在 resume 创建新 epoch。
- [x] 4.4 测试 total order、每帧一次提交、pause 前后提交、stop、late event、resume epoch 和 session closing。

## 5. Utilities And Migration

- [x] 5.1 实现固定参数与 allowlist 的 Sprint、Potion、Item capability，并通过普通 intent/attempt 执行；不添加通用 closed host work。
- [x] 5.2 用 Plan `Wait/Execute` 表达倒计时 utility，移除 countdown preinsertion。
- [ ] 5.3 迁移 Demo 与无 Timeline 的 Wotou ACR；更新有界 runtime/authoring diagnostics。
- [x] 5.4 全量移除 Slot、SlotAction、SlotMode、RotationSequence、forced/high-priority/utility queue、queue snapshot、adapter 及 repository reference。
- [x] 5.5 更新受影响的 CombatRoutine `AGENTS.md` 和 architecture 文档。

## 6. Verification

- [x] 6.1 建立共享 headless harness，运行 attempt、correlation、window、resolver、Plan、utility、control、reflection 和端到端测试。
- [x] 6.2 按 design 的 profile 运行 Release x64 benchmark：warmup 10000 frame、measurement 100000 frame，报告 B/frame、mean、p95、p99。
- [x] 6.3 运行 RotationSession reload/unload weak-reference 测试和 Simulator smoke test。
- [x] 6.4 运行 delta merge contract 测试、`dotnet build AEAssist4.sln` 和 `openspec validate replace-slot-scheduling-with-production-execution --strict`。
