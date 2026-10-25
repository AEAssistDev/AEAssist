## Why

现有 Slot/Sequence 与多种优先队列混合了决策、等待、提交和成功判定，难以保证最终验证、事件确认和每帧提交上限。依赖变更已经提供 immutable `CombatFrame`、`CombatEventBatch`、RotationSession 与 G2 `InvocationLease`，本变更直接复用这些边界建立单一生产执行管线。

## What Changes

- 以有序 `Always`、GCD、oGCD resolver 和 immutable `Plan` 替换 Slot/Sequence。
- resolver 仅返回 `NoDecision`、`Execute`、`StopLane` 或 `StopForFrame`；异常策略仅为 `Continue` 或 `Disable`。
- 统一动作结果为成功或 `ActionExecutionResult.Error(ErrorCode)`；code 是固定非本地化字符串，不允许任意动态错误字符串。
- `ActionAttempt` 只为 MemApi request 成功提交的动作创建，状态仅有 `Submitted`、`Confirmed`、`Rejected`、`TimedOut`、`Cancelled`；提交前失败和 request false 不创建 attempt。
- 统一消费 `CombatEventBatch`，以最小字段关联已提交 attempt；不新增 action envelope。
- `Plan` 仅由顺序 `Wait`、`Execute`、`Complete` step 组成，且同一时刻最多一个 active Plan；Execute 提交前失败或已提交 attempt 进入 Rejected/TimedOut/Cancelled 时直接 Abort。
- `NamedPlan` 直接提交 `PlanRequest`；`NamedCommand` 仅返回 `Completed`、`Rejected` 或 `RequestPlan`。
- Sprint、Potion、Item 是具体受控 utility，并与普通动作一样进入 `ActionAttempt`。
- 保留 pause/stop、提交前实时验证和每帧最多一次提交。
- 每次 Update 始终采样 `CombatFrame`、收集事件并关联已提交动作；当 GCD/oGCD 窗口均关闭时，跳过 Plan Execute、resolver、目标选择和新提交，而不是暂停整个战斗循环。
- **BREAKING**：一次性移除 Slot、SlotAction、SlotMode、RotationSequence、forced/high-priority/utility queue 及兼容层。

## Capabilities

### New Capabilities
- `combat-routine-resolver-pipeline`: 有序 resolver 与闭合结果、异常策略。
- `combat-routine-execution-windows`: 执行窗口、最终验证、attempt 与事件确认。
- `combat-routine-plans`: 单 active Plan、顺序 step 与 NamedPlan 请求。

### Modified Capabilities
- `combat-routine-scheduling`: 单一 execution 总序和旧 Slot 全量切换。
- `combat-routine-utility-actions`: Sprint、Potion、Item 受控入口。
- `combat-routine-runtime-control`: pause、stop 与 execution epoch 行为。
- `combat-routine-acr-authoring-context`: resolver、Plan、命名调用和 utility 创作边界。
- `combat-routine-authoring-diagnostics`: 新执行模型的有界诊断。

## Impact

- 影响 CombatRoutine 执行器、MemApi 事件适配、公开 contract、诊断、Simulator、Demo 与 Wotou ACR。
- 外部 ACR 必须迁移至 resolver、`ActionIntent` 和 `Plan`，不提供旧 API 兼容。
- 不包含 StrategyControl、Timeline、创作设置或 UI。
