## ADDED Requirements

### Requirement: Execution consumes CombatEventBatch
系统 SHALL 仅消费 frame contract 提供的 immutable `CombatEventBatch`，并逐条处理其中的动作事件，且 SHALL NOT 定义第二套 action envelope。MemApi producer thread SHALL NOT 调用 package code；新提交的 attempt SHALL NOT 消费提交前已冻结的 batch。

#### Scenario: Sampling 时收到 action event
- **WHEN** producer 在 frame N sampling 期间收到事件
- **THEN** 事件按 `CombatEventBatch` contract 冻结并由 execution thread 消费

### Requirement: Submitted attempts correlate deterministically
事件 SHALL 仅在 epoch、提交边界、actor、实际 action/item identity 兼容，且双方存在的 target 相同时完成 Submitted attempt。一个事件 SHALL 最多完成一个 attempt；compatible attempt SHALL 按提交顺序匹配；重复消费同一 batch event SHALL 不产生第二次 transition。未匹配事件 SHALL NOT 完成 attempt 或 Plan。

#### Scenario: 两个 attempt 使用同一 action
- **WHEN** 一个 compatible confirmation 到达
- **THEN** 仅最早提交的 compatible attempt 进入 Confirmed

### Requirement: ActionAttempt 只表示已提交动作
`ActionAttempt` SHALL 仅在 host request 返回 true 后创建，状态仅有 `Submitted`、`Confirmed`、`Rejected`、`TimedOut`、`Cancelled`。提交前失败和 request false SHALL NOT 创建 attempt。Terminal transition SHALL exact-once 且不可逆。

#### Scenario: 提交前验证失败
- **WHEN** execution-window gate 曾开放并产生 intent，但最终提交验证发现窗口已经关闭
- **THEN** 返回 error 并停止当前 Update，且不创建 attempt

### Requirement: Submission and confirmation are distinct
Host request 成功 SHALL 创建 Submitted attempt；request 返回 false SHALL 返回 `ActionExecutionResult.Error("RequestNotAccepted")`、记录 warning 且不创建 attempt；Confirmed SHALL 只来自 compatible `CombatEventBatch` 事件；缺少证据 SHALL 进入 TimedOut。

#### Scenario: Accepted request 没有确认事件
- **WHEN** Submitted attempt 到达 deadline
- **THEN** 它恰好一次进入 TimedOut

### Requirement: Weave budget reserves submitted work
提交的 oGCD SHALL 立即占用 weave budget，直到观察到 lock、attempt terminal 或对应 reset。后续 resolver SHALL 观察该 reservation，且不得因确认延迟产生额外 weave。

#### Scenario: 第一发 oGCD 尚未确认
- **WHEN** 同一 GCD cycle 评估另一发 oGCD
- **THEN** 可用 budget 已扣除第一发的 reservation

### Requirement: ExecutionWindow separates GCD and oGCD availability
`ExecutionWindow` SHALL 至少提供 `CanSubmitGcd` 与 `CanSubmitOgcd`。宿主 SHALL 使用当前动画锁、GCD queue window、读条、Submitted reservation、延迟和安全余量计算它们；单独的 animation-lock 值 SHALL NOT 直接代表整个循环暂停。尚未获得足够确认信息的 Submitted 动作 SHALL 保留 reservation，并关闭可能冲突的 lane，直到事件、动画锁观测或 terminal 状态允许重新计算。

#### Scenario: Submitted 动作尚未确认
- **WHEN** request 已成功但尚无足够事件或动画锁观测确定下一窗口
- **THEN** 冲突 lane 保持关闭，基础 Update 和确认关联继续运行

### Requirement: Final validation uses current host state
提交前 host SHALL 重新验证 session/execution epoch、当前对象表中同 `ObjectId` 目标的存在与可用性、action-target compatibility、可用 range/line、capability、action availability、window 和 deadline。目标解析或验证失败 SHALL 返回固定 `ErrorCode`，记录一条包含 rotation/session、action、target、code 等宿主值的 warning，并停止当前 Update 的动作执行。系统 SHALL NOT 选择 fallback、保留 blocker、提交其他替代动作或跨 Update 自动重试；下一 Update 由 ACR 根据新 `CombatFrame` 重新决策。

#### Scenario: 已选择目标消失
- **WHEN** 提交前当前对象表中不存在同 `ObjectId` 的可用目标
- **THEN** 不提交且不改选目标
