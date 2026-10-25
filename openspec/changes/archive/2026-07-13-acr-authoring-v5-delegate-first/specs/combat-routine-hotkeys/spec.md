# combat-routine-hotkeys Delta Specification

## MODIFIED Requirements

### Requirement: Hotkey 仅绑定 NamedCommand 或 NamedPlan
definition SHALL 以 `(PackageId, RotationId, hotkeyKey)` 标识，并引用当前 publication 的 `NamedCommandId` 或 `NamedPlanId`，或声明为 `PriorityRequestTemplate` 的 source key。不得绑定 direct action、target、arbitrary intent 或 callback。每个 hotkey 的 `Binding.Name` SHALL 在 rotation freeze 时命中已声明的 Plan binding、Command 或 PriorityRequestTemplate 集合；未命中 SHALL 在加载期以 `InvalidDefinition` 拒绝整候选，而不是在运行期静默不分派。

#### Scenario: 注册 callback context
- **WHEN** definition 携带 predicate 或 context callback
- **THEN** 完整 transaction 被拒绝

#### Scenario: Hotkey binding name misses every declared target
- **WHEN** a hotkey declares `Binding.Name = "start.unknown"` and no Plan binding, Command, or PriorityRequestTemplate with that name exists
- **THEN** rotation freeze rejects the candidate before publication, rather than the hotkey silently never firing
