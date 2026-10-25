## MODIFIED Requirements

### Requirement: Rotation freeze validates cross-references
`Rotation.Freeze()` SHALL reject the complete candidate when any declared reference does not resolve to an already-declared set: every `RotationHotkey.Binding.Name` SHALL reference a declared Command, Mutation, or PriorityRequestTemplate matching its `Binding.Kind`; every `UiControl.Binding`（Button）SHALL do the same; every mutation SHALL reference a declared setting key with a compatible value. 不存在 plan 名这一类引用——plan 只能由 ACR 代码按自己的 plan key 请求，因此 freeze 期没有"外部名字 → plan"的校验项。A failed cross-reference SHALL throw `InvalidOperationException`, mapped by the loader to `PackageResultReason.InvalidDefinition` with full directory rollback.

外部 timeline 的 action 目标引用 SHALL NOT 在 freeze 期校验——`NamedCommandInvocationAction`、`SettingMutationAction`、`TimelineVariableMutationAction` 与 `HotkeyInvocationAction` 的目标在 timeline 从磁盘加载时对照当前 rotation 声明的声明名单校验，任一未命中使该次加载被拒绝且不发布该 timeline。

#### Scenario: Hotkey references an undeclared binding
- **WHEN** a rotation declares a hotkey whose `Binding.Name` is `"hotkey.unknown"` but no Command, Mutation, or PriorityRequestTemplate with that name exists
- **THEN** freeze throws and the candidate rolls back, instead of the hotkey silently never dispatching at runtime

#### Scenario: Hotkey 的绑定种类与目标集合不匹配
- **WHEN** 一个 hotkey 声明 `BindingKind.Mutation`，但同名键只在 PriorityRequestTemplate 集合里存在
- **THEN** freeze 拒绝整候选，不把它当作命中

#### Scenario: 非战斗热键绑定动作类目标
- **WHEN** 一个 hotkey 声明 `CombatOnly=false` 且绑定 `PriorityRequest`
- **THEN** freeze 拒绝整候选

#### Scenario: Timeline references an undeclared mutation
- **WHEN** 外部 timeline JSON 的 `SettingMutationAction` 用了未声明的 mutation key
- **THEN** 该 timeline 在加载期被拒绝且不发布，rotation 本身照常运行
