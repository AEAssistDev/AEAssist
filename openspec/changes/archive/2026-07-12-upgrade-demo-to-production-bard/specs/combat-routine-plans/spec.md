# combat-routine-plans Delta Specification

## MODIFIED Requirements

### Requirement: Plan is an immutable ordered sequence
RotationSession SHALL 注册 immutable dynamic Plan definition whose callback receives stable plan, activation, and step identity plus the current `CombatFrame`. A callback SHALL return a closed `Wait`, `Execute`, `Complete`, `Skip`, or `Abort` result for that invocation and MAY choose the next declared step from bounded immutable sequence data; it SHALL NOT return a delegate, mutable queue, arbitrary workflow object, or direct submission. Each activation SHALL have one host-owned current step, deadline, retry count, and transition history. Countdown-relative steps SHALL use explicit millisecond offsets from an available countdown fact.

#### Scenario: Wait 条件尚未满足
- **WHEN** active Plan 到达 Wait result and its condition remains false
- **THEN** Plan 保持该 step，且不创建 attempt

#### Scenario: Countdown fact is unavailable
- **WHEN** an opener step requires a countdown-relative offset but countdown availability is unavailable
- **THEN** the callback can only wait, skip, or abort under declared policy and the host does not treat countdown as zero

### Requirement: Execute step binds ActionAttempt
Execute SHALL 通过 scheduler 唯一 submission gate 执行并 carry the host-owned current activation/step identity, catalog action, explicit target, deadline, and retry/skip/abort policy. Closed execution window SHALL 保持当前 step unless its deadline expires. Request true SHALL create and bind one Submitted attempt; only Confirmed SHALL complete that execution. Pre-submit blocker, request false, Rejected, TimedOut, or Cancelled SHALL invoke the closed step policy: bounded retry from a fresh later frame, skip to a declared next step, or abort with a fixed reason. callback 返回非法 result 或抛出 SHALL 以 `CallbackFault` Abort. Pause SHALL freeze progression; resume and every forced interruption SHALL re-evaluate the current step against a fresh frame before further submission.

#### Scenario: Bound attempt 被拒绝
- **WHEN** Execute 绑定的 attempt 进入 Rejected and the step policy is Abort
- **THEN** Plan records the terminal attempt and aborts with the mapped stable reason

#### Scenario: Retry policy has capacity
- **WHEN** an attempt times out and the step allows another retry
- **THEN** the Plan retains the same activation and step identity, increments its bounded retry count, and waits for a fresh frame before producing another intent

#### Scenario: Forced request interrupts a step
- **WHEN** policy permits a forced request to run while a Plan step is active
- **THEN** the Plan does not advance and re-evaluates its current step after the interruption without reusing an old target or window

### Requirement: Only one Plan is active
同一 RotationSession SHALL 最多有一个 active Plan activation。Plan 仅由显式 `PlanRequest` 启动；已有 active Plan 时，新请求 SHALL 获得确定的 rejected/busy 结果，而不是自动排队或抢占。Activation, current step, retry state, frozen target, and countdown binding SHALL belong to the current `SessionId` and execution epoch and SHALL be cancelled on stop, reload, territory/runtime-session invalidation, or owner close.

#### Scenario: Active Plan 存在
- **WHEN** 另一个有效 PlanRequest 到达
- **THEN** 请求被拒绝且 active Plan 不变

#### Scenario: Reload occurs during opener
- **WHEN** the owning rotation session is replaced while an opener is active
- **THEN** the activation is cancelled, its target and retry state are cleared, and no step migrates to the replacement session
