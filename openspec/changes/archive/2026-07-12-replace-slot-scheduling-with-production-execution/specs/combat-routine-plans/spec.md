## ADDED Requirements

### Requirement: Plan is an immutable ordered sequence
RotationSession SHALL 注册 immutable Plan，step 仅为 `Wait`、`Execute`、`Complete` 且按声明顺序推进。Plan SHALL NOT 动态生成 step、分支为通用工作流或自动激活。

#### Scenario: Wait 条件尚未满足
- **WHEN** active Plan 到达 Wait step 且条件为 false
- **THEN** Plan 保持该 step，且不创建 attempt

### Requirement: Only one Plan is active
同一 RotationSession SHALL 最多有一个 active Plan。Plan 仅由显式 `PlanRequest` 启动；已有 active Plan 时，新请求 SHALL 获得确定的 rejected/busy 结果，而不是自动排队或抢占。

#### Scenario: Active Plan 存在
- **WHEN** 另一个有效 PlanRequest 到达
- **THEN** 请求被拒绝且 active Plan 不变

### Requirement: Execute step binds ActionAttempt
Execute step SHALL 仅在动作提交成功后绑定 current attempt，且仅在 Confirmed 后正常前进。提交前失败 SHALL 记录 warning 并直接 Abort；Rejected、TimedOut 或 Cancelled SHALL 直接 Abort。Plan SHALL NOT 定义上层失败 policy 或自动再次执行动作。Wait MAY 跨 Update 保持条件等待，这不属于动作失败重试。

#### Scenario: Bound attempt 被拒绝
- **WHEN** Execute 绑定的 attempt 进入 Rejected
- **THEN** Plan 记录 terminal attempt 并 Abort

### Requirement: NamedPlan directly submits PlanRequest
NamedPlan invocation SHALL 解析 current publication 并直接提交一个值 `PlanRequest`，不提供 prepare/commit 阶段。NamedCommand SHALL 仅返回 `Completed`、`Rejected` 或 `RequestPlan`，且 SHALL NOT 返回 intent 或 deferred work。

#### Scenario: NamedCommand 请求 Plan
- **WHEN** callback 返回 RequestPlan
- **THEN** host 按普通 PlanRequest 规则接受或拒绝该请求

### Requirement: Callbacks reuse the G2 InvocationLease
Resolver、Plan 和 NamedCommand callback SHALL 复用 G2 唯一 `InvocationLease` 并直接接收当前 `CombatFrame`。Lease SHALL 仅在当前 callback、session、publication 和 epoch 有效；回调结束后使用 SHALL 被拒绝，frame 与集合引用 SHALL NOT 跨 Update 保留。

#### Scenario: Callback 保留 lease
- **WHEN** package 在 callback 返回后使用 lease
- **THEN** 操作失败且不创建请求或 attempt
