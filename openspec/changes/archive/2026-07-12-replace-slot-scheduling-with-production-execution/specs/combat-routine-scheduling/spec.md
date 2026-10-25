## ADDED Requirements

### Requirement: Execution owns the combat frame phase
Execution subsystem SHALL 是唯一 `CombatFramePhase.Execution` owner。Control gate SHALL 在任何 package callback 前生效；随后系统 SHALL 在同一确定顺序中采样 frame/`CombatEventBatch`、更新既有 Submitted attempt、交付 lifecycle、计算 execution windows、按开放 lane 处理 Plan 与 resolver、最终验证/提交并更新 diagnostic。基础采样、事件、Submitted 关联、control 和 diagnostic SHALL 每次 Update 运行；MemApi callback SHALL NOT 调用 package code，其他 subsystem SHALL NOT 建立第二 execution pump。

#### Scenario: Frame 开始时已 pause
- **WHEN** control gate 观察到 pause
- **THEN** 本帧不运行可推进 execution 的 package callback

### Requirement: Closed execution windows skip new action decisions
宿主 SHALL 根据动画锁、GCD queue window、读条、Submitted reservation、延迟和安全余量计算 `CanSubmitGcd` 与 `CanSubmitOgcd`。当两者均为 false 时，系统 SHALL 跳过 Plan Execute、Always/GCD/oGCD resolver、目标选择和新提交，但 SHALL 继续 frame/event、Submitted 关联、timeline 观察、control 和 diagnostic。窗口关闭 SHALL 是正常等待，SHALL NOT 返回 `ErrorCode` 或记录 warning。系统 SHALL NOT 仅因动画锁大于零暂停整个战斗循环。

#### Scenario: 动画锁期间没有开放执行窗口
- **WHEN** 当前 `CanSubmitGcd` 和 `CanSubmitOgcd` 均为 false
- **THEN** 本次 Update 不调用动作决策 callback，但仍发布 frame/events 并处理 Submitted confirmation

#### Scenario: GCD queue window 在动画锁结束前开放
- **WHEN** `CanSubmitGcd` 为 true 且 `CanSubmitOgcd` 为 false
- **THEN** 系统只运行可产生 GCD 的决策路径，不运行 oGCD 路径

### Requirement: Each frame submits at most one action
Plan、resolver 和 Sprint/Potion/Item SHALL 共享同一 submission gate。每个 frame SHALL 最多开始一个新 game action request，且 request 前 SHALL 使用当前 host state 完成最终验证。

#### Scenario: Plan 与 resolver 同时可执行
- **WHEN** active Plan 已提交一个 action
- **THEN** 本帧 resolver 不再提交第二个 action

### Requirement: Lifecycle and execution events are exactly once
Active RotationSession SHALL 按 execution 顺序接收 lifecycle、attempt transition、Plan terminal 和 named request terminal 值事件。每个 committed transition SHALL 恰好交付一次；request acceptance SHALL NOT 表示 action confirmation。

#### Scenario: Action 在下一 frame 确认
- **WHEN** frame N 提交且 frame N+1 收到 confirmation
- **THEN** 同一 attempt 先产生 Submitted，再产生 Confirmed

### Requirement: Single-pipeline cutover is atomic
Repository SHALL 在一个 contract version 内将所有 consumer 切换至 execution。Feature flag、adapter、dual write、兼容 queue 和 Slot/execution 混合模式 SHALL NOT 存在。

#### Scenario: 检查 legacy API
- **WHEN** 检查公开 contract 与 repository reference
- **THEN** 不存在 Slot、Sequence、forced/high-priority/utility queue 或 alternate pump

## REMOVED Requirements

### Requirement: Slot APIs use concise CombatRoutine-local names
**Reason**: Slot authoring 被 resolver、intent、attempt 和 Plan 替代。
**Migration**: 从 resolver 返回 intent，或定义 Plan Execute step。

### Requirement: Scheduler owns queue state
**Reason**: Queue state 被单一 execution pipeline 替代。
**Migration**: 使用 resolver、PlanRequest 或具体 utility capability。

### Requirement: Forced queue takes precedence
**Reason**: 不再存在 forced work 或通用 host work。
**Migration**: 使用 Plan 或 Sprint/Potion/Item capability。

### Requirement: High-priority queues are separated by GCD window
**Reason**: GCD/oGCD queue 被 execution window 与 resolver lane 替代。
**Migration**: 注册对应 lane 并声明 window。

### Requirement: Only the active rotation produces normal decisions
**Reason**: Active RotationSession 的 Plan 与 resolver 直接定义 normal decisions。
**Migration**: 在 active RotationSession transaction 注册 definition。

### Requirement: Slot retry and expiry are tracked
**Reason**: 新执行模型不保留旧 Slot 动作失败重试。
**Migration**: 动作失败结束当前 Update；Plan Execute 失败时 Abort，下一 Update 由 ACR 根据新 `CombatFrame` 重新决策。

### Requirement: SlotAction supports wait and virtual actions
**Reason**: Wait 是 Plan step，不再伪装为 action。
**Migration**: 使用 Plan Wait 或 Complete step。

### Requirement: RotationSequence supports fixed action chains
**Reason**: RotationSequence 被 immutable Plan 替代。
**Migration**: 注册 Plan，并按需发布 NamedPlan。

### Requirement: Rotation lifecycle events are available
**Reason**: Legacy callback 无法表达 attempt terminal transition。
**Migration**: 消费 exact-once execution value event。

### Requirement: Combat state drives scheduling
**Reason**: 旧 requirement 混合 observation、control 与 countdown insertion。
**Migration**: 读取 CombatFrame；用 control gate 和 Plan Wait 表达行为。

### Requirement: Scheduler records action diagnostics
**Reason**: Slot diagnostic 被 execution value snapshot 替代。
**Migration**: 读取 resolver、固定 `ErrorCode`、attempt 和 Plan diagnostic。

### Requirement: Utility action queues preserve source information
**Reason**: Utility queue 与 current-slot snapshot 已删除。
**Migration**: 从 Sprint/Potion/Item attempt 读取 source identity。
