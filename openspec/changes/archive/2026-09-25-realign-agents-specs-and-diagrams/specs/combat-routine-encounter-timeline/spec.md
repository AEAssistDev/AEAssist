## MODIFIED Requirements

### Requirement: 外部 Timeline 数据加载
宿主 SHALL 支持从 `Timelines/{territoryId}/{rotationId}.json` 加载外部 timeline 数据，回退顺序为 territory-specific → `Timelines/default/{rotationId}.json` → 无 timeline。JSON SHALL 映射到 `TimelinePublication` 纯值结构；JSON 顶层 MAY 携带 `schemaVersion`，缺省按 `1` 处理，取值不受支持的 JSON SHALL 被拒绝并回退。宿主 SHALL 在加载时校验所有 trigger action 引用命中当前 Rotation 声明的词表：mutation key 命中 `RotationUi` 的 `Mutations`、plan 名命中已声明的 `PlanBinding`、command 名命中已声明的 `Command`、hotkey key 命中 `RotationUi` 的 `Hotkeys`；variable 名 SHALL 命中该 timeline 自身 `variables` 列表声明的名字。未命中 SHALL 拒绝该 timeline 并回退。territory 变化时 SHALL 重新加载匹配的 timeline。

#### Scenario: 进入特定 Boss 战
- **WHEN** 玩家进入 territoryId=1122 且当前 rotation 为 `demo.bard`
- **THEN** 宿主加载 `Timelines/1122/bard.json`，校验通过后 publish 到 `TimelineRuntime`

#### Scenario: 无匹配 timeline 时回退
- **WHEN** territoryId=1122 无对应 JSON 且 default 存在
- **THEN** 宿主加载 `Timelines/default/bard.json` 作为兜底

#### Scenario: timeline 引用未声明的 mutation
- **WHEN** 外部 JSON 包含 `SettingMutationAction("unknown.key")` 但当前 Rotation 未声明该 mutation
- **THEN** 宿主拒绝该 timeline，记录诊断，回退到 default 或无 timeline

#### Scenario: JSON 声明不支持的 schemaVersion
- **WHEN** 外部 JSON 顶层 `schemaVersion` 为不受支持的取值
- **THEN** 宿主以非法 JSON 拒绝该 timeline，回退到 default 或无 timeline

### Requirement: Timeline 热键触发 action
Contracts SHALL 提供 `HotkeyInvocationAction(string HotkeyKey)` trigger action。加载期 SHALL 校验 `HotkeyKey` 命中 `RotationUi` 的 `Hotkeys` 已声明的 hotkey key 集合，未命中 SHALL 拒绝该 timeline 并回退。执行时 SHALL 取该 hotkey 已声明的 binding，走与物理热键相同的 dispatch 路径（`BindingDispatcher`），SHALL NOT 检查 hotkey 的 `Conditions` 或 enabled 状态——timeline 触发视为强制执行。运行期查不到对应 hotkey key 时 SHALL 安全跳过该次派发，SHALL NOT 抛异常或中断本帧。

#### Scenario: Timeline 触发 hotkey binding
- **WHEN** timeline trigger 携带 `HotkeyInvocationAction("hotkey.potion")` 且条件满足
- **THEN** 宿主通过 `BindingDispatcher` 派发该 hotkey 的 binding（Command/Plan/PriorityRequest），效果等同于物理热键按下

#### Scenario: 引用未声明的 hotkey
- **WHEN** timeline action 引用 `"hotkey.unknown"` 但 Rotation 未声明该 hotkey
- **THEN** 该 timeline 在加载期被拒绝，回退到 default 或无 timeline

#### Scenario: 运行期热键查找缺失
- **WHEN** timeline 的 hotkey action 在运行期找不到对应的已声明 hotkey key
- **THEN** 宿主用默认 binding 安全跳过该次派发，不抛空引用异常、不中断本帧

### Requirement: Timeline trigger 支持批量 action
一个 `TimelineTrigger` SHALL 可携带多个 `TimelineTriggerAction`，在 commit 时原子入队。批量 action 的典型组合包括：多个 `SettingMutationAction`（批量设置 QT）+ `NamedPlanRequestAction`（触发 opener）+ `HotkeyInvocationAction`（触发 hotkey）。

#### Scenario: 一个 trigger 批量设置多个 QT 并触发 plan
- **WHEN** 倒计时 ≤ 15s trigger 携带 `[Setting("burst.on"), Setting("songs.on"), Plan("start.opener.3g100")]`
- **THEN** commit 原子入列全部 action，下一 evaluation 同时生效
