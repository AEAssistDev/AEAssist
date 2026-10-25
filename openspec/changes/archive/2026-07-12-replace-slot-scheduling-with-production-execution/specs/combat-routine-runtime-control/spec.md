## MODIFIED Requirements

### Requirement: Runtime snapshot is observable
系统 SHALL 提供 cold-path、versioned value snapshot，显示 enabled/paused/stopped、execution epoch、active RotationSession、bounded attempts、active Plan、pending PlanRequest、resolver outcome、weave reservation、lifecycle 和 typed reason。Snapshot SHALL 不暴露 mutable collection 或 external object，也不得调用 package code。

#### Scenario: Submitted attempt 等待确认
- **WHEN** request 已接受但未收到 terminal event
- **THEN** snapshot 显示 Submitted、attempt identity、实际 action、target 和 deadline

### Requirement: Runtime stop and pause are explicit
Control gate SHALL 在 package callback 前生效。Pause/disabled SHALL 禁止 callback 和新提交，冻结 Plan/request deadline，并继续关联 Submitted attempt；resume SHALL 保持 epoch。Stop SHALL exact-once 取消 Submitted attempt、active Plan 和 pending request，使 lease 失效并关闭 epoch；resume SHALL 创建新 epoch且不得关联旧事件。RotationSession closing SHALL 使用 stop 等价边界。

#### Scenario: Pause 时收到 confirmation
- **WHEN** Submitted attempt 收到 compatible event
- **THEN** attempt 可进入 terminal 状态，但不运行 package callback或产生新提交

#### Scenario: Stop 后 resume
- **WHEN** stopped execution 恢复
- **THEN** 新 epoch 启动，旧事件与 lease 不能影响它
