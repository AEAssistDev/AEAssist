## Context

本变更依赖 `establish-combat-frame-and-target-contracts` 的 immutable `CombatFrame`/`CombatEventBatch`，以及 `isolate-combat-routine-package-sessions` 的 RotationSession、dispatcher、publication 和 G2 `InvocationLease`。不定义第二套 lease 或 action event envelope。

## Goals / Non-Goals

**Goals:**

- 用单线程、有界、可确认的执行管线替换 Slot/Sequence。
- 保证 control gate、最终实时验证、每帧最多一次提交和 pause/stop。
- 提供足够简单的 resolver、Plan、NamedPlan/NamedCommand 与 utility contract。

**Non-Goals:**

- 动态工作流、Plan 自动激活或多 active Plan 仲裁。
- 通用 host work、任意 action/target payload 或兼容层。
- StrategyControl、Timeline、创作设置和 UI。

## Decisions

### 1. Execution owns one frame order

唯一 execution phase 按 control gate、dispatcher、sample/freeze、关联既有 Submitted attempt、发布 frame、交付 lifecycle、计算 execution windows、按窗口运行 Plan/resolver、最终验证与提交、诊断执行。基础采样、事件冻结、Submitted 关联、控制处理和诊断每次 Update 都运行。新提交不能消费当前 `CombatEventBatch`，全管线每帧最多提交一次。

### 2. 执行窗口只暂停新动作决策

宿主根据当前动画锁、GCD queue window、读条、已提交 reservation、延迟和安全余量计算 `CanSubmitGcd` 与 `CanSubmitOgcd`。不能只用 `AnimationLockRemainingMs > 0` 直接暂停整个循环。两者都为 false 时，本次 Update 不调用 Plan Execute、Always/GCD/oGCD resolver、目标选择或新提交；窗口关闭是正常等待，不返回 `ErrorCode` 或记录 warning。只有 GCD 窗口开放时只运行可产生 GCD 的路径；只有 oGCD 窗口开放时只运行可产生 oGCD 的路径。

存在尚未获得足够确认信息的 Submitted 动作时，宿主 SHALL 保留对应 submission reservation，并默认关闭可能产生冲突提交的 lane，直到事件、动画锁观测或 terminal 状态使窗口可重新计算。timeline 仍可读取当前 frame/events，但其 NamedCommand/NamedPlan dispatch 也必须经过同一窗口 gate。

### 3. Reuse the G2 InvocationLease

resolver、Plan 和 NamedCommand 回调直接使用 G2 唯一 `InvocationLease` 并直接接收当前 `CombatFrame`。lease 只受 callback 生命周期、RotationSession、publication 和 execution epoch 约束；回调后使用即失败，frame 与集合引用不得跨 Update 保留。本变更不增加 prepare/commit handle 或公共 frame 身份。

### 4. Resolver is a short circuit pipeline

每条 lane 按优先级和注册顺序调用 resolver。结果为 `NoDecision`、`Execute`、`StopLane`、`StopForFrame`；`Execute` 选出一个 intent 并结束本帧决策。异常策略仅为 `Continue` 或 `Disable`，禁用作用于当前 publication。候选选择是 resolver 内部实现，host 不做跨 resolver 评分。

### 5. 提交前失败结束当前 Update

resolver 或 Plan 产生 intent 后，目标解析、最终验证和 MemApi request 属于同一次动作执行。目标解析或最终验证失败时返回 `ActionExecutionResult.Error(ErrorCode)`；request 返回 false 时返回 `ActionExecutionResult.Error("RequestNotAccepted")`。每个 code 必须是稳定、固定、非本地化字符串，例如 `TargetMissing`、`TargetUnavailable`、`SourceUnavailable`、`InvalidTarget`、`OutOfRange`、`LineOfSightBlocked`、`ActionUnavailable`、`WindowUnavailable`、`CapabilityDenied`、`RequestNotAccepted`，不得生成任意动态错误字符串。`WindowUnavailable` 仅表示预检查开放并产生 intent 后，最终提交验证发现窗口已关闭；预检查阶段窗口关闭只是正常跳过，不产生 error。

失败时记录一条 warning，包含 rotation/session、action、target、`ErrorCode` 等宿主值；停止本次 Update 的动作执行，不提交替代动作、不 fallback、不保留 blocker、不跨 Update 自动重试。下一次 Update 由 ACR 根据新 `CombatFrame` 重新决策。只有 request 返回 true 后才创建 `ActionAttempt`，状态仅为 `Submitted`、`Confirmed`、`Rejected`、`TimedOut`、`Cancelled`。

### 6. Correlation uses minimum evidence

执行器只消费冻结的 `CombatEventBatch`。attempt 保存 epoch、提交序号、actor、actual action/item identity、可选 target 和 deadline；事件必须同 epoch、序号晚于提交边界、actor 与实际 identity 相同，可选 target 在双方均存在时相同。按提交顺序匹配首个 compatible Submitted attempt；batch 自身的 stream/sequence identity 用于重复消费防护，不做 semantic timestamp-bucket dedup。首个 terminal 事件获胜，未匹配事件仅作为 external observation。

### 7. Plan is an immutable sequence

`Plan` 是 immutable 的 `Wait`、`Execute`、`Complete` 顺序列表。一个 RotationSession 同时最多一个 active Plan，不自动激活；只有显式 `PlanRequest` 可在空闲时启动。`Execute` 在提交成功后绑定 attempt，确认后前进；提交前失败直接 Abort，已提交 attempt 进入 Rejected、TimedOut 或 Cancelled 时也直接 Abort。Plan 不定义上层失败策略或业务动作重试。`Wait` 可跨 Update 检查声明条件，不生成动态 step，也不属于动作失败重试。

`NamedPlan` 解析并直接提交 `PlanRequest`。`NamedCommand` 回调仅返回 `Completed`、`Rejected` 或 `RequestPlan`，不能生产 intent 或延期，也没有 prepare/commit 阶段。

### 8. Utilities use normal attempts

不建立通用 closed host work。Sprint、Potion、Item 各有固定参数、目标规则和 allowlist，解析为普通 intent，经过相同 window、最终验证、每帧提交上限、attempt correlation 与 control gate。倒计时行为由显式 Plan 的 `Wait`/`Execute` 表达。

### 9. Pause and stop remain distinct

Pause 禁止 package callback 和新提交，冻结 Plan/请求 deadline，但继续关联 Submitted attempt；resume 保持 epoch。Stop 取消 Submitted attempt、active Plan 和待处理请求，使 lease 失效并关闭 epoch；resume 创建新 epoch，旧事件不得关联。RotationSession closing 使用同一取消边界。

## Risks / Trade-offs

- 平台确认信号不足时 attempt 超时，不推断成功。
- 简化 correlation 可能遇到重复同动作；提交序号、FIFO 和每帧一次提交限制误匹配范围。
- 单 active Plan 放弃自动编排能力，换取明确所有权和可预测行为。

## Verification Profile

共享 headless harness 使用确定性 clock/frame 和 Mock action API/`CombatEventBatch`。性能 profile 固定为 Release x64、TieredPGO on、Server GC off、独占进程、warmup 10000 frame、measurement 100000 frame；覆盖 idle、64 个 `NoDecision` resolver、30-step waiting Plan、event correlation、Submitted weave reservation 和 diagnostics-disabled，并报告 B/frame、mean、p95、p99。

## Migration Plan

1. 落地 attempt、window、correlation 和单 execution phase。
2. 落地 resolver、Plan、命名请求和具体 utility。
3. 迁移 Demo、Wotou、诊断与测试。
4. 一次性删除所有 Slot/Sequence/queue API 与实现。

不保留双管线或兼容模式。
