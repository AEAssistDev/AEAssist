## MODIFIED Requirements

### Requirement: Authoring diagnostics snapshot is available
系统 SHALL 提供有界、versioned value snapshot，显示 execution phase、resolver outcome、window/reservation、固定 `ErrorCode`、`ActionAttempt` 状态、active Plan/step、named request、utility source、control/epoch 和 recent terminal result。Snapshot SHALL NOT 保留 delegate、lease、exception、任意动态错误字符串、Slot/Sequence 或 mutable collection。

#### Scenario: 提交前验证失败
- **WHEN** 最终验证返回 `OutOfRange`
- **THEN** snapshot 记录固定 code，且不存在对应 attempt

### Requirement: Lifecycle events are observable
系统 SHALL 对 rotation lifecycle、attempt transition、Plan terminal、named request 和 manual external observation 记录有界 counter/last-event。每个 committed transition SHALL 恰好记录一次，且不得改变 execution behavior。

#### Scenario: Submitted action 确认
- **WHEN** Submitted attempt 收到 compatible confirmation
- **THEN** diagnostic 依次显示 Submitted 和 Confirmed，且 attempt identity 相同

### Requirement: Diagnostics failures do not break scheduling
Diagnostic overflow 或 formatting failure SHALL 使用有界策略隔离，且 SHALL NOT 停止 resolver、Plan、correlation 或 submission。

#### Scenario: Diagnostic capacity 耗尽
- **WHEN** event 数量超过 snapshot buffer capacity
- **THEN** 旧值按既定策略丢弃或覆盖，execution 继续
