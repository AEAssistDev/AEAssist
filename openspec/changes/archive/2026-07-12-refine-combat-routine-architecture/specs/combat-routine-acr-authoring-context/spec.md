## MODIFIED Requirements

### Requirement: Rotation context exposes production execution services
系统 SHALL 固定 callback 签名为 `Resolver(CombatFrame, ResolverContext)->ResolverResult`、`PlanStep(CombatFrame, PlanContext)->PlanStepResult`、`NamedCommand(CombatFrame, NamedCommandContext)->NamedCommandResult`、`Lifecycle(LifecycleEvent, CombatFrame?)->void` 与 `ExecutionEvent(ExecutionEvent, CombatFrame)->void`。所有 context、frame 和借用集合仅到直接 callback 返回为止；不得跨调用保存。注册 SHALL 进入当前 session 唯一 registry 并复用 `InvocationLease`；context SHALL NOT 暴露 MemApi、Core 类型、scheduler collection、通用提交或诊断 callback。strategy/timeline 未发布时 SHALL 返回 `Unavailable(NotPublished)`。

#### Scenario: Rotation 实现完整 combat loop
- **WHEN** ACR 注册 resolver、Plan、authoring values 和 execution-event callback
- **THEN** 它只依赖 Contracts 即可读取 frame、决策动作并观察 attempt terminal 结果

#### Scenario: Timeline 未发布
- **WHEN** package 查询当前 timeline binding 而宿主没有活动 timeline
- **THEN** context 返回 unavailable 且不创建空的平行 runtime

#### Scenario: Lifecycle 在没有 frame 的关闭阶段调用
- **WHEN** close 在 framework Update 之外投递 Exit
- **THEN** `LifecycleEvent` 为 Exit 且 `CombatFrame?` 为 null，其他 callback 签名不变

### Requirement: Execution registration is transactional and session-scoped
Resolver、Plan、NamedPlan、NamedCommand、lifecycle、execution-event、authoring publication、strategy consumer 与 timeline binding SHALL 在 candidate RotationSession transaction 中共同校验并原子发布。重复 key/name、未解析绑定或 schema 错误 SHALL 拒绝完整 candidate；closing SHALL 拒绝新调用、取消 owned work，并在 unload 前释放全部 delegate 和 publication root。

#### Scenario: Authoring button 引用未知 flow
- **WHEN** candidate 的 authoring schema 引用未注册 NamedCommand
- **THEN** 完整 candidate commit 失败且当前 publication 保持不变

### Requirement: Authoring values are published automatically
宿主 SHALL 在每个 Update boundary 将当前 rotation 的 control、setting 与 host preference 纯值快照自动组合进该 session 的 authoring publication，并将同一 immutable publication 提供给本帧决策 callback。package SHALL NOT 主动拉取 mutable registry。mutation 在提交它的 callback 返回后验证，最早于下一 Update 可见；session replacement 后旧 publication SHALL stale。

#### Scenario: UI 修改 Toggle
- **WHEN** frame N 的 UI request 成功修改作者值
- **THEN** frame N 决策仍读取旧值，frame N+1 的 callback 自动读取新 publication
