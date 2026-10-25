## ADDED Requirements

### Requirement: Standard 和 FullCustom 共用 named-flow 分发
宿主 SHALL 渲染并校验全部支持的 Standard component：Toggle、Button、Select、Slider 和 Text。绑定 NamedCommand 或 NamedPlan 的 Button、hotkey 和 FullCustom request SHALL 使用同一个 current-publication dispatcher，并获得相同的封闭结果。label SHALL 由宿主 localization service 解析；缺失 key 时 SHALL 显示明确 fallback 并记录有限诊断。

#### Scenario: Standard Button 调用 NamedPlan
- **WHEN** 用户点击绑定 current rotation NamedPlan 的 Standard Button
- **THEN** 宿主通过共享 dispatcher 提交 named plan，并显示 accepted 或 rejected 结果

#### Scenario: 控件值不合法
- **WHEN** Select、Slider 或 Text mutation 不符合已发布 schema
- **THEN** 宿主拒绝该 mutation，不修改 persisted authoring state，并记录有限 validation diagnostic
