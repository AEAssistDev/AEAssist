# combat-routine-control-panel Delta Specification

## MODIFIED Requirements

### Requirement: RotationControlPanel 使用强类型 control definitions
每个 definition SHALL 以 `(PackageId, RotationId, controlKey)` 标识，并使用与 Private Settings、ACR page 共享的 closed host UI component schema。Toggle、Select、Slider、ordered unique list、bounded structured list SHALL 使用 typed immutable values；Button SHALL 无 value并绑定当前 `NamedCommandId` 或 `NamedPlanId`。Definitions MAY declare stable visibility/enabled dependencies over other typed setting keys and named flow mutations for complete list/order replacement. They SHALL NOT contain arbitrary ImGui, predicate, renderer, or mutation callbacks, and there SHALL be no third dispatch path.

#### Scenario: Button 被持续按住
- **WHEN** 用户跨 frames 持有 Button
- **THEN** host 仅为 press edge prepare 一次 NamedCommand 或 NamedPlan invocation，且不存储 button value

#### Scenario: Bard song order changes
- **WHEN** a named flow commits a valid unique ordered list of declared songs
- **THEN** the next settings snapshot exposes the complete immutable replacement order and no partially edited list is visible

#### Scenario: Dependent QT is disabled
- **WHEN** a parent QT value makes a child threshold inapplicable
- **THEN** the host evaluates the declared dependency deterministically while preserving the child's persisted typed value

### Requirement: Control mutations 在 main thread 上事务性发布
active RotationSession SHALL 仅在 framework main thread 接受完整 candidate transaction。duplicate key、非法 default/layout/dependency、dependency cycle、非法 Select option、非有限或倒置 Slider bounds、default 超界、ordered-list duplicate/unknown item、structured-list schema/capacity error、重复 component identity、未解析 NamedCommand/NamedPlan 及不兼容 value kind SHALL 拒绝整个 transaction。UI and named-flow mutation SHALL write one pending immutable candidate and SHALL NOT modify the current frame's settings snapshot.

#### Scenario: Slider default 超出范围
- **WHEN** schema 的 Slider default 小于 minimum 或大于 maximum
- **THEN** 完整 schema transaction 被拒绝且最后有效 publication 保持

#### Scenario: Custom opener exceeds capacity
- **WHEN** a Bard custom-opener mutation contains more steps than the declared host bound
- **THEN** the complete mutation is rejected and the prior opener remains published

#### Scenario: QT dependencies form a cycle
- **WHEN** two control definitions depend on each other
- **THEN** candidate preparation rejects the complete control publication
