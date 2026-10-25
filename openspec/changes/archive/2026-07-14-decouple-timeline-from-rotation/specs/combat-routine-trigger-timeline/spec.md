## MODIFIED Requirements

### Requirement: Trigger action 只有五类
action SHALL 仅为 `StrategyControlMutation`、`NamedPlanRequest`、`NamedCommandInvocation`、`TimelineVariableMutation`、`SettingMutation`、`HotkeyInvocation`。NamedPlan 与 NamedCommand SHALL 通过当前 rotation session 的统一 named-flow dispatcher，并返回 Accepted、Rejected 或 Unavailable terminal 结果；不得仅因 definition 缺失而静默完成。NamedPlan action 是 timeline 唯一 plan 生产路径，Plan control 只允许或保持 plan。HotkeyInvocation SHALL 通过当前 rotation session 的统一 hotkey dispatch 路径（BindingDispatcher），SHALL NOT 检查 hotkey Conditions 或 enabled 状态——timeline 触发视为强制执行。每个 timeline action 的目标引用 SHALL 在 rotation freeze 时命中已声明集合：`NamedPlanRequestActionV1`/`NamedCommandInvocationActionV1` 的目标名 SHALL 命中已声明的 Plan binding 或 Command；`SettingMutationActionV1.SettingKey` SHALL 命中已声明的 `NamedSettingMutation`；`TimelineVariableMutationActionV1` 的变量名 SHALL 命中已声明的 timeline variable；`HotkeyInvocationActionV1.HotkeyKey` SHALL 命中已声明的 `RotationUi.Hotkeys` key。未命中 SHALL 在加载期以 `InvalidDefinition` 拒绝整候选。

#### Scenario: NamedCommand 不存在
- **WHEN** activation 引用当前 publication 未注册的 NamedCommand
- **THEN** activation prepare 失败且完整 candidate 不产生任何可见副作用

#### Scenario: Timeline mutation key declared but never defined
- **WHEN** a timeline action references `SettingMutationActionV1("burst.on")` but no `NamedSettingMutation` with key `"burst.on"` is declared in the rotation UI
- **THEN** rotation freeze rejects the candidate before publication, rather than the timeline action silently no-op'ing at runtime

#### Scenario: Timeline hotkey key not declared
- **WHEN** a timeline action references `HotkeyInvocationActionV1("hotkey.unknown")` but no `RotationHotkey` with key `"hotkey.unknown"` is declared
- **THEN** rotation freeze rejects the candidate before publication

#### Scenario: Timeline triggers hotkey binding
- **WHEN** a trigger carries `HotkeyInvocationActionV1("hotkey.potion")` and its condition rises
- **THEN** the host dispatches that hotkey's binding (Command/Plan/PriorityRequest) via BindingDispatcher regardless of the hotkey's Conditions or enabled state
