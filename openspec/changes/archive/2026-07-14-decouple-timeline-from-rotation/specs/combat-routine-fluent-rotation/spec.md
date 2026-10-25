## ADDED Requirements

### Requirement: 外部 Timeline 加载与 Rotation 词表交叉校验
`TimelineRuntime.Publish(TimelinePublicationV1, SessionId)` SHALL 在 publish 前校验全部 trigger action 的目标引用命中当前 Rotation 声明的词表。新增 `HotkeyInvocationActionV1` 的目标 SHALL 命中 `RotationUi.Hotkeys` key 集合。`TimelineRuntime.Commit` SHALL 处理 `HotkeyInvocationActionV1` 类型：将其加入 `_pendingNamed`（或等价的 hotkey dispatch 队列），在下一 Update 的 dispatch 阶段经 `BindingDispatcher` 派发。

#### Scenario: Commit 处理 HotkeyInvocation action
- **WHEN** candidate commit 包含 `HotkeyInvocationActionV1("hotkey.potion")`
- **THEN** TimelineRuntime 将其加入 pending dispatch 队列，下一 Update 经 BindingDispatcher 派发
