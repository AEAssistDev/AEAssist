## ADDED Requirements

### Requirement: Hotkey 仅绑定 NamedCommand 或 NamedPlan
definition SHALL 以 `(PackageId, RotationId, hotkeyKey)` 标识，并引用当前 publication 的 `NamedCommandId` 或 `NamedPlanId`。不得绑定 direct action、target、arbitrary intent 或 callback。

#### Scenario: 注册 callback context
- **WHEN** definition 携带 predicate 或 context callback
- **THEN** 完整 transaction 被拒绝

### Requirement: Hotkey context 由宿主状态判断
宿主 SHALL 使用当前 input、focus、typing、pause、combat、job、territory 和 target kind 判断 binding 是否可用。package SHALL NOT 提供 context callback、delegate 或 live query。

#### Scenario: 输入焦点在文本框
- **WHEN** host 状态为 IsTyping
- **THEN** 普通 combat hotkey 不分派

### Requirement: Priority、消费和预算由宿主限制
priority、repeat delay/interval、每帧 evaluation 和 invocation 数量 SHALL 由宿主 clamp。consume policy 仅为封闭 enum，并按 capability 校验。冲突按 priority、specificity 和稳定注册顺序解决。

#### Scenario: 首个 binding 被拒绝
- **WHEN** ConsumeOnAccepted candidate 返回 Rejected
- **THEN** 继续尝试下一个 candidate

### Requirement: Hotkey override 稳定持久化
`rotation-hotkeys.json` SHALL 通过共享 `AtomicJsonStore` 保存 enabled/chord override，并按稳定 owner/key reconciliation。capture SHALL 抑制 dispatch；reload 时 held chord 不得合成 press edge。

#### Scenario: Reload 时 chord 仍按下
- **WHEN** replacement session 启动
- **THEN** release 后再次按下才分派
