## ADDED Requirements

### Requirement: 外部 Timeline 数据加载
宿主 SHALL 支持从 `Timelines/{territoryId}/{rotationId}.json` 加载外部 timeline 数据，回退顺序为 territory-specific → `Timelines/default/{rotationId}.json` → 无 timeline。JSON SHALL 映射到 `TimelinePublicationV1` 纯值结构并携带 schema version。宿主 SHALL 在加载时校验所有 trigger action 引用命中当前 Rotation 声明的词表（mutation key 在 `RotationUi.Mutations`、plan binding 在 `PlanBindings`、command 在 `Commands`、hotkey 在 `RotationUi.Hotkeys`、variable 在 `Variables`），未命中 SHALL 拒绝该 timeline 并回退。territory 变化时 SHALL 重新加载匹配的 timeline。

#### Scenario: 进入特定 Boss 战
- **WHEN** 玩家进入 territoryId=1122 且当前 rotation 为 `demo.bard`
- **THEN** 宿主加载 `Timelines/1122/bard.json`，校验通过后 publish 到 TimelineRuntime

#### Scenario: 无匹配 timeline 时回退
- **WHEN** territoryId=1122 无对应 JSON 且 default 存在
- **THEN** 宿主加载 `Timelines/default/bard.json` 作为兜底

#### Scenario: timeline 引用未声明的 mutation
- **WHEN** 外部 JSON 包含 `SettingMutationActionV1("unknown.key")` 但当前 Rotation 未声明该 mutation
- **THEN** 宿主拒绝该 timeline，记录诊断，回退到 default 或无 timeline

### Requirement: Timeline 热键触发 action
Contracts SHALL 新增 `HotkeyInvocationActionV1(string HotkeyKey)` trigger action。freeze 期 SHALL 校验 `HotkeyKey` 命中 `RotationUi.Hotkeys` 已声明的 hotkey key 集合，未命中 SHALL 在 `Rotation.Freeze()` 拒绝整候选。执行时 SHALL 走与物理热键相同的 dispatch 路径（`BindingDispatcher`）， SHALL NOT 检查 hotkey 的 `Conditions` 或 enabled 状态——timeline 触发视为强制执行。

#### Scenario: Timeline 触发 hotkey binding
- **WHEN** timeline trigger 携带 `HotkeyInvocationActionV1("hotkey.potion")` 且条件满足
- **THEN** 宿主通过 BindingDispatcher 派发该 hotkey 的 binding（Command/Plan/PriorityRequest），效果等同于物理热键按下

#### Scenario: 引用未声明的 hotkey
- **WHEN** timeline action 引用 `"hotkey.unknown"` 但 Rotation 未声明该 hotkey
- **THEN** freeze 在 `Rotation.Freeze()` 期拒绝整候选

### Requirement: Timeline trigger 支持批量 action
一个 `TimelineTriggerV1` SHALL 可携带多个 `TimelineTriggerActionV1`，在 commit 时原子入队。批量 action 的典型组合包括：多个 `SettingMutationActionV1`（批量设置 QT）+ `NamedPlanRequestActionV1`（触发 opener）+ `HotkeyInvocationActionV1`（触发 hotkey）。Contracts SHALL 提供 fluent builder helper 简化多 action trigger 声明。

#### Scenario: 一个 trigger 批量设置多个 QT 并触发 plan
- **WHEN** 倒计时 ≤ 15s trigger 携带 `[Setting("burst.on"), Setting("songs.on"), Plan("start.opener.3g100")]`
- **THEN** commit 原子入列全部 action，下一 evaluation 同时生效
