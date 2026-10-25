# combat-routine-hotkeys Delta Specification

## MODIFIED Requirements

### Requirement: Hotkey 仅绑定 NamedCommand 或 NamedPlan
definition SHALL 以 `(PackageId, RotationId, hotkeyKey)` 标识，并引用当前 publication 的 `NamedCommandId`、`NamedPlanId`, or a declared scheduler-backed `PriorityRequestTemplate`. A request template SHALL contain only a catalog action key, explicit target selector, lane, bounded priority/TTL, optional replacement key, and closed context conditions; dispatch SHALL instantiate a pure-value request owned by the current session. It SHALL NOT bind a direct game action call, arbitrary intent, callback, host object, or mutable queue.

#### Scenario: 注册 callback context
- **WHEN** definition 携带 predicate 或 context callback
- **THEN** 完整 transaction 被拒绝

#### Scenario: Bard action hotkey dispatches
- **WHEN** an eligible press edge selects a valid Bard priority-request template
- **THEN** the host freezes its target and submits one request to the normal scheduler without directly calling the game action API

### Requirement: Hotkey repeat is edge-based and bounded
不允许 repeat 的 binding SHALL 仅在 press edge 分派。允许 repeat 的 binding SHALL 在初始 edge accepted for dispatch 后等待宿主限制的 delay，再按宿主限制的 interval 产生 repeat；a held frame SHALL NOT be treated as a new edge. release、focus loss、capture、typing capture、pause、stop、disable、reload、session/epoch change 或 context 失效 SHALL 清除 held/repeat state，恢复时不得合成 edge or replay a missed repeat. Each generated repeat SHALL undergo fresh context, target, request replacement, and scheduler validation.

#### Scenario: pause 时按键持续按住
- **WHEN** chord 在 pause 前按下并保持到 resume
- **THEN** resume 不分派 edge 或 repeat，必须 release 后再次按下

#### Scenario: Repeat context becomes invalid
- **WHEN** a combat-only Bard hotkey is held while combat ends
- **THEN** held/repeat state is cleared and re-entering combat does not dispatch until a new press edge

### Requirement: Priority、消费和预算由宿主限制
priority、request TTL、repeat delay/interval、每帧 evaluation、named invocation 和 priority-request 数量 SHALL 由 profile 封闭范围校验或 clamp。冲突全序 SHALL 为：priority 降序；满足条件数降序；chord modifier 数降序；chord key 数降序；`PackageId`、`RotationId`、`hotkeyKey` 按 ordinal 升序；最后 registration sequence 升序。消费仅为 `ConsumeOnDispatch|ConsumeOnAccepted`；Rejected or Unavailable under `ConsumeOnAccepted` SHALL continue to the next candidate, and one generated edge/repeat SHALL dispatch each binding at most once.

#### Scenario: 首个 ConsumeOnAccepted 候选被拒绝
- **WHEN** 排序第一的 candidate 返回 Rejected
- **THEN** 宿主继续尝试下一候选，直到 Accepted 或预算耗尽

#### Scenario: Scheduler accepts a priority request
- **WHEN** a `ConsumeOnAccepted` action hotkey receives `Accepted` from the request scheduler
- **THEN** the input is consumed even though actual action submission may occur in a later eligible execution window
