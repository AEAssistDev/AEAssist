# combat-routine-authoring-diagnostics Delta Specification

## MODIFIED Requirements

### Requirement: Authoring diagnostics snapshot is available
系统 SHALL 在 production diagnostics snapshot 中提供 authoring partition，包含当前 selected rotation 的 ControlPanel、Hotkeys、Host Preferences、Private Settings、strategy、timeline、Standard UI, resolver decisions, dynamic Plan transitions, priority requests, frozen targets, final-validation blockers, and submitted/confirmed execution history. 每个 section SHALL 使用 profile 的固定 ring capacity，满时丢弃 oldest 并增加 dropped count。记录 SHALL include the values needed to explain decisions and correlate current-session lifecycle events, including stable owner identity、`SessionId`、host-issued invocation/request/activation/step/attempt ID、resolver/lane/catalog key、frozen `ObjectId` or finite location、reason/code、revision、sequence/time and counts；未注册或未发布的 section SHALL 显示 `Unavailable(NotPublished)`. To preserve bounded immutable publication and deterministic lifetime, it SHALL NOT retain a `CombatFrame`, exception, delegate, mutable request/queue, host object, assembly, or ALC.

#### Scenario: Timeline 未发布
- **WHEN** selected rotation 没有活动 timeline binding
- **THEN** diagnostics 的 timeline section 显示 unavailable，execution 与 authoring 其他 section 仍可用

#### Scenario: Bard resolver intentionally holds
- **WHEN** a resolver returns NoDecision because a required gauge fact is unavailable
- **THEN** diagnostics identify the resolver invocation and closed unavailable-fact reason without retaining the gauge payload

#### Scenario: Frozen target fails final validation
- **WHEN** a previously resolved target disappears before submission
- **THEN** diagnostics correlate resolver/request/plan identity, frozen `ObjectId`, validation blocker, and no-attempt outcome

#### Scenario: section 容量耗尽
- **WHEN** authoring section 新记录超过 profile capacity
- **THEN** 丢弃 oldest、保留 newest 并增加该 section dropped count

### Requirement: Lifecycle events are observable
系统 SHALL 保留 production execution 与 strategy/timeline 已定义 lifecycle events，并累积记录 authoring registry publication/closing、catalog/sampler generation publication、snapshot publication、resolver invocation/result/disable、Plan activation/step/retry/skip/abort、priority-request accept/select/replace/cancel/expire、hotkey edge/repeat clearing、frozen-target resolution、final validation、attempt submitted/confirmed/terminal、writer transition 和 recovery。Records SHALL preserve stable correlation identities and source without creating a new execution ledger, and SHALL NOT change scheduling、timeline、input、persistence or action outcomes.

#### Scenario: Submitted action 确认
- **WHEN** Submitted attempt 收到 compatible confirmation
- **THEN** diagnostic 依次显示 Submitted 和 Confirmed，且 attempt identity 相同

#### Scenario: Priority request is replaced
- **WHEN** a Bard request with a replacement key supersedes a pending request
- **THEN** diagnostics record the old request as Replaced and the new request as Accepted under the same session without exposing queue contents

#### Scenario: Rotation reload 关闭 authoring features
- **WHEN** active RotationSession 被替换
- **THEN** diagnostics record revoke/drain/request and plan cancellation/sampler swap/ID cleanup while preserving bounded lifecycle history

### Requirement: Diagnostics failures do not break scheduling
系统 SHALL 隔离 diagnostics collection、formatting、storage 和 rendering，使其不改变 resolver order, scheduler execution, Plan or priority-request state, frozen-target validation, strategy/timeline outcome、registry or catalog publication、input dispatch、migration 或 store commit。失败仅更新对应 partition failure state; inability to write a diagnostic SHALL NOT retry, cancel, confirm, or submit an action.

#### Scenario: Diagnostic capacity 耗尽
- **WHEN** event 数量超过 snapshot buffer capacity
- **THEN** 旧值按既定策略丢弃或覆盖，execution 继续

#### Scenario: Validation diagnostic writer fails
- **WHEN** formatting a Bard target blocker fails
- **THEN** the action remains blocked, no fallback is selected, and only the diagnostic partition reports failure
