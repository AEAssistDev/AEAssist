# combat-routine-trigger-timeline Delta Specification

## MODIFIED Requirements

### Requirement: Condition 是封闭 AST
condition SHALL 仅包含 bounded boolean composition, typed compare, event match, stable identity check, action-state fact, versioned gauge fact, source-aware status fact, encounter fact, and target/entity geometry/count fact. Every node SHALL declare closed missing-data behavior where `Unknown` never equals `False` unless the node explicitly tests availability. Node count, depth, collection operands, and string/key lengths SHALL be bounded. Scripts, reflection, delegates, arbitrary action IDs outside the frozen catalog, live queries, service providers, package objects, and host globals SHALL be rejected.

#### Scenario: 时间线提供 script
- **WHEN** condition 携带 script 或 callback
- **THEN** binding 被拒绝

#### Scenario: Bard gauge condition is unavailable
- **WHEN** a song trigger compares repertoire but the gauge partition is unavailable
- **THEN** the condition evaluates `Unknown` and does not activate a false-branch action implicitly

#### Scenario: Target-count condition evaluates
- **WHEN** a typed condition counts hostile hitboxes in declared geometry from the current frame
- **THEN** it returns a deterministic value without selecting a target or querying the live object table

### Requirement: Trigger action 只有四类
action SHALL 仅为 `StrategyControlMutation`、`NamedPlanRequest`、`NamedCommandInvocation`、`TimelineVariableMutation`, where named flows MAY produce a validated scheduler-backed Bard priority request through their declared result. Typed Bard action operations SHALL therefore be represented by a published named flow or Plan and SHALL NOT add a direct timeline submission path. NamedPlan 与 NamedCommand SHALL 通过当前 rotation session 的统一 named-flow dispatcher，并返回 Accepted、Rejected 或 Unavailable terminal 结果；不得仅因 definition 缺失而静默完成。Plan control only requests or retains a host-managed Plan.

#### Scenario: NamedCommand 不存在
- **WHEN** activation 引用当前 publication 未注册的 NamedCommand
- **THEN** activation prepare 失败且完整 candidate 不产生任何可见副作用

#### Scenario: Bard timeline requests an action flow
- **WHEN** a typed Bard condition activates a published named command that returns a priority request
- **THEN** the request enters the normal scheduler with timeline source identity and no action is submitted directly by timeline

### Requirement: 时间线复用既有 session 与 InvocationLease
时间线 SHALL 使用宿主唯一 production timeline runtime，并绑定当前 rotation publication、`TimelineSessionId` 与 execution epoch。涉及 package 的 NamedCommand/NamedPlan callback SHALL receive stable callback invocation identity and 通过 rotation session 的统一 registry 获取 `InvocationLease`; timeline SHALL NOT create a second callback registry, scheduler, mutable trigger global, or action pump. Rotation or timeline replacement, close, stop, territory/runtime-session change, or revoke SHALL clear Bard activation/once/cooldown/transient state before new-scope evaluation and SHALL reject stale identities.

#### Scenario: 当前 rotation 没有 timeline
- **WHEN** production Update 到达 timeline evaluation 阶段但没有活动 binding
- **THEN** runtime 报告 unavailable 并继续无 timeline 的职业循环

#### Scenario: Rotation reloads after activation preparation
- **WHEN** commit observes a different rotation session or execution epoch
- **THEN** the complete activation is rejected and no old Bard mutation or request reaches the new session
