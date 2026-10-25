## ADDED Requirements

### Requirement: Rotation context exposes production execution services
系统 SHALL 为每个 RotationSession 提供当前 immutable `CombatFrame`、resolver 注册、immutable Plan/NamedPlan、NamedCommand、Sprint/Potion/Item、target selection、diagnostic、execution event 和 dispatcher。resolver、Plan、NamedCommand SHALL 复用 G2 `InvocationLease`；context SHALL NOT 暴露 MemApi implementation、Slot/Sequence、scheduler collection、通用 action submission、StrategyControl、Timeline、创作设置或 UI。

#### Scenario: Rotation 实现 combat loop
- **WHEN** ACR 注册 resolver 和 Plan
- **THEN** 它无需访问 Slot queue 即可产生并确认动作

### Requirement: Execution registration is transactional and session-scoped
Resolver、Plan、NamedPlan、NamedCommand 和 lifecycle registration SHALL 在 active RotationSession transaction 中原子发布。重复 key/name SHALL 拒绝完整 candidate；closing SHALL 拒绝新调用、取消 owned work，并在卸载前释放 delegate。

#### Scenario: Candidate 包含重复 command name
- **WHEN** registration commit 发现重复 NamedCommand name
- **THEN** commit 失败且 previous publication 继续生效

### Requirement: Named inputs are publication-bound
NamedPlan SHALL 直接提交 `PlanRequest`；NamedCommand SHALL 仅产生 `Completed`、`Rejected` 或 `RequestPlan`。调用 SHALL 解析 current publication，并在 replacement、stop 或 closing 后失效；caller SHALL NOT 提供任意 action、target、intent 或 delegate。

#### Scenario: Publication 在调用前变更
- **WHEN** caller 使用旧 publication identity 调用 NamedPlan
- **THEN** 请求被拒绝且不调用旧或新 definition

## REMOVED Requirements

### Requirement: Rotation context exposes authoring services
**Reason**: 旧 context 暴露 QT、hotkey Slot、routine service 和 setting folder。
**Migration**: 使用 RotationSession-scoped resolver、Plan、NamedPlan/NamedCommand、utility、diagnostic 和 dispatcher。

### Requirement: Runtime data is host-boundary safe
**Reason**: 旧 DTO 未精确定义 frame 与 invocation 边界。
**Migration**: 使用 immutable `CombatFrame` 和 G2 `InvocationLease` 下产生的值结果。

### Requirement: Authoring services are rotation-scoped
**Reason**: 旧 scope 围绕废弃的 QT、hotkey Slot 和 setting folder。
**Migration**: 将 registration、invocation、delegate 和 pending operation 绑定 RotationSession publication。
