## MODIFIED Requirements

### Requirement: Control mutations 在 main thread 上事务性发布
active RotationSession SHALL 仅在 framework main thread 接受完整 candidate transaction。duplicate key、非法 default/layout、非法 Select option、非有限或倒置 Slider bounds、default 超界、重复 component identity、未解析 NamedCommand/NamedPlan 及不兼容 value kind SHALL 拒绝整个 transaction。UI mutation SHALL 写入 pending candidate，不得修改当前 frame 的 authoring snapshot。

#### Scenario: Slider default 超出范围
- **WHEN** schema 的 Slider default 小于 minimum 或大于 maximum
- **THEN** 完整 schema transaction 被拒绝且最后有效 publication 保持

#### Scenario: Button 引用未知 NamedPlan
- **WHEN** schema commit 无法在同一 rotation publication 解析 Button binding
- **THEN** transaction 被拒绝且不创建不可执行控件

### Requirement: ControlValueSnapshot 为 frame-bound immutable typed value
Host SHALL 在每个 Update boundary 自动发布 immutable `ControlValueSnapshot`，包含 `(PackageId, RotationId)`、`SessionId`、publication version 与完整 closed typed values，并将其作为当前 authoring publication 的一部分提供给 resolver、Plan、NamedCommand、BattleUpdate 和 execution-event callback。读取 SHALL 返回 `Found(ControlValue)`、`UnknownKey`、`WrongKind(expected, actual)` 或 `StaleSnapshot(expectedSessionId, actualSessionId)`，不得 coercion、fallback 或读取 mutable registry。

#### Scenario: Resolver 读取刚发布的作者值
- **WHEN** frame N+1 开始且 frame N mutation 已提交
- **THEN** frame N+1 resolver 从 callback publication 读取新 typed value

#### Scenario: Resolver 使用错误 kind
- **WHEN** resolver 将 Select key 作为 Bool 读取
- **THEN** 返回 WrongKind 且 snapshot 与 persisted value 不变
