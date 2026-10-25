## ADDED Requirements

### Requirement: RotationControlPanel 使用强类型 control definitions
每个 definition SHALL 以 `(PackageId, RotationId, controlKey)` 标识，并使用与 Private Settings、ACR page 共享的 closed host UI component schema。Toggle、Select、Slider SHALL 使用 typed value；Button SHALL 无 value并绑定当前 `NamedCommandId` 或 `NamedPlanId`。不得存在第三 dispatch path。

#### Scenario: Button 被持续按住
- **WHEN** 用户跨 frames 持有 Button
- **THEN** host 仅为 press edge prepare 一次 NamedCommand 或 NamedPlan invocation，且不存储 button value

### Requirement: Control mutations 在 main thread 上事务性发布
active RotationSession SHALL 仅在 framework main thread 接受完整 candidate transaction。duplicate key、invalid schema/default/layout、incompatible update 或 unresolved NamedCommand/NamedPlan SHALL 拒绝整个 transaction。UI mutation SHALL 写入 pending candidate，不得修改 current frame snapshot。

#### Scenario: Frame 内改变 Toggle
- **WHEN** UI 在 frame N 改变 Toggle
- **THEN** frame N resolver 仍读取旧值，最早在 frame N+1 publication 读取新值

### Requirement: ControlValueSnapshot 为 frame-bound immutable typed value
Host SHALL 在每个 Update boundary 发布一个 immutable `ControlValueSnapshot`，包含 `(PackageId, RotationId)`、`SessionId`、publication version 和 closed typed values。resolver SHALL 只读取当前 Update snapshot。读取 SHALL 返回 `Found(ControlValue)`、`UnknownKey`、`WrongKind(expected, actual)` 或 `StaleSnapshot(expectedSessionId, actualSessionId)`；不得 coercion、fallback 到其他 kind 或读取 mutable registry。

#### Scenario: Resolver 以错误 kind 读取
- **WHEN** resolver 将 Select key 作为 Bool 读取
- **THEN** 返回 `WrongKind(Bool, OptionKey)`，且 snapshot 和 persisted value 不变

### Requirement: Control values 和 layouts 按稳定身份 reconciliation
Host SHALL 在 `rotation-control-panel.json` 中通过共享 `AtomicJsonStore` 保存 Toggle/Select/Slider value 与 layout。compatible value SHALL 保留，new/invalid key SHALL 使用 default，incompatible schema SHALL 通过纯函数 migration 或 reset。ImGui ID SHALL 从稳定 owner/key 派生。

#### Scenario: 同名 RotationId 位于不同 package
- **WHEN** 两个 package 声明相同 RotationId 和 controlKey
- **THEN** 两者的 value、layout 和 UI ID 完全隔离

### Requirement: Control registry 遵循 RotationSession lifetime
Registry、UI 和 pending work SHALL 仅保存 host values 与 `InvocationLeaseId`。closing SHALL 拒绝新 mutation/invocation、撤销并 drain IDs、清空 ID tables/runtime definitions，并使旧 snapshot 返回 `StaleSnapshot`；不得保留 delegate、`InvocationLease`、external object 或 ALC。

#### Scenario: Reload 后读取旧 snapshot
- **WHEN** replacement session 使用旧 `SessionId` snapshot
- **THEN** 返回 `StaleSnapshot`，不调用旧 package，且旧 ALC 可回收
