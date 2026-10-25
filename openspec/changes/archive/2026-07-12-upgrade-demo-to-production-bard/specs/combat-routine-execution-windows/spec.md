# combat-routine-execution-windows Delta Specification

## MODIFIED Requirements

### Requirement: ExecutionWindow separates GCD and oGCD availability
`ExecutionWindow` SHALL provide `CanSubmitGcd`, `CanSubmitOgcd`, current GCD cycle identity, GCD remaining and queue-open milliseconds, animation-lock remaining milliseconds, exact remaining weave budget, and eligibility for first weave, second weave, policy-controlled third weave, and cross-GCD wait. Window preference SHALL be a closed value allowing any eligible weave, first, second, policy-controlled third, or wait-until-next-GCD; preference SHALL NOT mutate host weave counters or force a closed window open. 宿主 SHALL 使用当前动画锁、GCD queue window、读条、Submitted reservation、延迟和安全余量计算这些值。尚未获得足够确认信息的 Submitted 动作 SHALL 保留 reservation，并关闭可能冲突的 lane，直到事件、动画锁观测或 terminal 状态允许重新计算。

#### Scenario: Submitted 动作尚未确认
- **WHEN** request 已成功但尚无足够事件或动画锁观测确定下一窗口
- **THEN** 冲突 lane 保持关闭，基础 Update 和确认关联继续运行

#### Scenario: Bard requests second weave only
- **WHEN** the first weave has completed but latency and lock leave insufficient safe time for a second weave
- **THEN** the second-weave preference remains ineligible and no action is submitted

#### Scenario: Third weave policy is disabled
- **WHEN** an intent prefers a third weave and host policy disallows triple weaving
- **THEN** the intent waits or expires according to its owner semantics without changing host weave count

### Requirement: Final validation uses current host state
提交前 host SHALL 重新验证 session/execution epoch、catalog and resolved action identity、当前对象表中同 frozen `ObjectId` 目标的存在与可用性、action-target compatibility、hitbox-aware range/line/geometry、unlock、cooldown/charge、capability、action availability、window preference/budget 和 deadline。Potion/Item SHALL 使用 item-specific live validation。目标解析或验证失败 SHALL 返回固定 `ErrorCode`，记录一条包含 rotation/session、action、frozen target、window、blocker code 等宿主值的 warning，并停止当前 Update 的动作执行。系统 SHALL NOT 重新解析动态目标、选择 fallback、提交替代动作或跨 Update 自动重试；Plan/request owner MAY only re-evaluate from a later fresh frame under its declared policy.

#### Scenario: 已选择目标消失
- **WHEN** 提交前当前对象表中不存在同 `ObjectId` 的可用目标
- **THEN** 不提交且不改选目标

#### Scenario: Target moves outside hitbox-aware range
- **WHEN** the frozen target still exists but current hitbox geometry fails the action range check
- **THEN** final validation returns a stable range blocker and the game action API is not called

#### Scenario: Potion becomes unavailable
- **WHEN** a planned potion loses its usable charge before final validation
- **THEN** item validation blocks submission and no `ActionAttempt` is created
