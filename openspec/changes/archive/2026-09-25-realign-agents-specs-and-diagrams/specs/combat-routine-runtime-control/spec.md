## REMOVED Requirements

### Requirement: Runtime snapshot is observable
**Reason**: 这条 requirement 要求的不是"快照可观测"，而是快照上**累积**一组 timeline 运行期身份：execution epoch、`TimelineSessionId`/binding version、Combat identity、显式 Encounter identity、所属 Encounter 的 Phase identity、strategy/control publication version、active/pending activation counts、pending command/direct NamedPlan counts、variable schema/storage version 与各固定容量 overflow counter。承载它们的那个可选运行期快照字段（StrategyTimelineRuntimeSnapshot，已删除，仅作历史记录）连同 `src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatRoutineSnapshot.cs` 上的声明，已在 `83b9a92 ACR深度重构 阶段性提交3` 整体删除——该 commit 的 diff 就是这段字段的移除，属于被砍掉的过度设计。生产代码里唯一读它的地方是 `CombatRoutineModule.cs:59-66`，读的是执行纪元和窗口本身，从未读过这组身份。保留至今的 `TimelineSessionId` 只活在 `TimelinePublication`（`Strategy/StrategyTimelineContracts.cs:217`），只在 timeline 运行期内部流转（`CombatRoutineService.cs:147` 把它传给 timeline 求值，`TimelineRuntime.cs:314` 存为当前会话），没有任何宿主 UI 或对外快照消费它。
**Migration**: 见本规格新增的 "Runtime snapshot exposes host state"。运行期快照继续公开，但只含宿主状态本身；Combat/Encounter/Phase identity 仍由 timeline 侧维护（约束见本规格 "Combat Encounter Phase identity 彼此独立"），不再经运行期快照外露。

## ADDED Requirements

### Requirement: Runtime snapshot exposes host state
宿主 SHALL 暴露一份不可变的运行期快照（`CombatRoutineSnapshot`），只含宿主状态：`Version`、`IsEnabled`/`IsPaused`/`IsStopped`、`Epoch`、`CurrentRotationKey`、`Window`、`Attempts`、`PlanState`、`LastResult` 与 `Diagnostics`。快照 SHALL 只含纯值：SHALL NOT 携带 callback、lease、frame/batch、session 或 package 对象，也 SHALL NOT 因此新增 UI。

#### Scenario: Submitted attempt 等待确认
- **WHEN** request 已接受但未收到 terminal event
- **THEN** 快照里对应 `ActionAttempt` 的 `State` 是 `Submitted`，并带 `Id`、`ActualId`、`TargetObjectId` 与 `DeadlineMs`

#### Scenario: 快照不携带宿主内部对象
- **WHEN** 调用方读取快照
- **THEN** 每个字段都是纯值或 Contracts 类型，取不到 callback、lease 或 package 对象
