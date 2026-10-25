## MODIFIED Requirements

### Requirement: Trigger action 只有六类
action SHALL 仅为 `StrategyControlMutation`、`NamedPlanRequest`、`NamedCommandInvocation`、`TimelineVariableMutation`、`SettingMutation`、`HotkeyInvocation`。NamedPlan 与 NamedCommand SHALL 通过当前 rotation session 的统一 named-flow dispatcher，并返回 Accepted、Rejected 或 Unavailable terminal 结果；不得仅因 definition 缺失而静默完成。NamedPlan action 是 timeline 唯一 plan 生产路径，Plan control 只允许或保持 plan。HotkeyInvocation SHALL 通过当前 rotation session 的统一 hotkey dispatch 路径（`BindingDispatcher`），SHALL NOT 检查 hotkey Conditions 或 enabled 状态——timeline 触发视为强制执行。每个 timeline action 的目标引用 SHALL 在外部 JSON 加载期对照已声明集合校验：`NamedPlanRequestAction`/`NamedCommandInvocationAction` 的目标名 SHALL 命中已声明的 plan binding 或 command；`SettingMutationAction.MutationKey` SHALL 命中已声明的 `NamedSettingMutation`；`TimelineVariableMutationAction` 的变量名 SHALL 命中该 timeline 自身声明的变量；`HotkeyInvocationAction.HotkeyKey` SHALL 命中已声明的 `RotationHotkey` key。未命中的 timeline SHALL 在加载期被拒绝并回退（记诊断），SHALL NOT 让 rotation 候选加载失败——宿主对 rotation 声明的交叉校验只覆盖 hotkey 自身 `Binding` 的目标名，不涉及 timeline 内容。运行期派发时若热键 key 查不到对应 `RotationHotkey`（例如 timeline 引用了未声明的热键），查找 SHALL 安全跳过（用默认 binding）、SHALL NOT 直接解引用空值中断本帧。

#### Scenario: NamedCommand 不存在
- **WHEN** activation 引用当前 publication 未注册的 NamedCommand
- **THEN** activation prepare 失败且完整 candidate 不产生任何可见副作用

#### Scenario: Timeline mutation key declared but never defined
- **WHEN** 外部 timeline JSON 引用 `SettingMutationAction("burst.on")` 但 rotation UI 未声明 key 为 `"burst.on"` 的 `NamedSettingMutation`
- **THEN** 该 timeline 在加载期被拒绝并回退，而不是运行期静默 no-op

#### Scenario: Timeline hotkey key not declared
- **WHEN** 外部 timeline JSON 引用 `HotkeyInvocationAction("hotkey.unknown")` 但未声明 key 为 `"hotkey.unknown"` 的 `RotationHotkey`
- **THEN** 该 timeline 在加载期被拒绝并回退

#### Scenario: 运行期热键查找缺失
- **WHEN** timeline 的 hotkey action 在运行期找不到对应的已声明 `RotationHotkey`
- **THEN** 宿主用默认 binding 安全跳过该次派发，不抛空引用异常、不中断本帧

#### Scenario: Timeline triggers hotkey binding
- **WHEN** a trigger carries `HotkeyInvocationAction("hotkey.potion")` and its condition rises
- **THEN** the host dispatches that hotkey's binding (Command/Plan/PriorityRequest) via `BindingDispatcher` regardless of the hotkey's Conditions or enabled state

### Requirement: Timeline variable 由本 change 拥有
`TimelineValue` SHALL 仅为 `Bool|Int64|FiniteDouble|Utf8String|DurationMs|Entity|StringSet`。变量 SHALL 归属具体 timeline session、声明 scope 与 schema version；`Entity` SHALL 仅为 Transient，并同时绑定 territory/runtime session identity。territory、runtime session、owner timeline session 或声明 scope 失效时 SHALL 在下一 evaluation 前清除对应 Entity/Transient 值。activation 读取 base snapshot，自身 mutation 仅在原子 commit 后的下一 evaluation 可见。

#### Scenario: runtime session 切换
- **WHEN** Entity variable 的 runtime session identity 不再当前
- **THEN** 该值在 trigger evaluation 前失效且不得按 DataId 恢复
