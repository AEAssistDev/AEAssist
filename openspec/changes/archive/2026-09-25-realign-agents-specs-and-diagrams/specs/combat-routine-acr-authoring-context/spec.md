## MODIFIED Requirements

### Requirement: Rotation context exposes production execution services
系统 SHALL 固定 callback 签名为 `Resolver(ICombatFrame, IResolverContext)->ResolverResult`、`PlanStep(ICombatFrame, IPlanContext)->PlanStepResult`、`NamedCommand(ICombatFrame, INamedCommandContext)->NamedCommandResult`、`Lifecycle(LifecycleEvent, ICombatFrame?, ILifecycleContext)->void` 与 `ExecutionEvent(ExecutionEvent, ICombatFrame, IExecutionEventContext)->void`。所有 context、frame 和借用集合仅到直接 callback 返回为止；不得跨调用保存。context SHALL 只暴露 `ExecutionEpoch`、`Invocation` 和 `TryGetSetting`（后者供设置 reader 扩展方法用），以及各具体 context 自己的 `ActivationId`/`StepKey` 等成员；读设置 SHALL 用 `ReadBool`/`ReadInt`/`ReadOption` 这组扩展方法。注册 SHALL 进入当前 session 唯一 registry 并复用 `InvocationLease`；context SHALL NOT 暴露 MemApi、Core 类型、scheduler collection、通用提交或诊断 callback。strategy/timeline 未发布时 SHALL 返回 `Unavailable`（`NotPublished`）。

#### Scenario: Rotation 实现完整 combat loop
- **WHEN** ACR 注册 resolver、Plan、authoring values 和 execution-event callback
- **THEN** 它只依赖 Contracts 即可读取 frame、决策动作并观察 attempt terminal 结果

#### Scenario: Timeline 未发布
- **WHEN** package 查询当前 timeline binding 而宿主没有活动 timeline
- **THEN** context 返回 unavailable 且不创建空的平行 runtime

#### Scenario: Lifecycle 在没有 frame 的关闭阶段调用
- **WHEN** close 在 framework Update 之外投递 Exit
- **THEN** `LifecycleEvent` 为 Exit 且 `ICombatFrame?` 为 null，其他 callback 签名不变

### Requirement: Execution registration is transactional and session-scoped
Resolver、Plan、Plan binding、NamedCommand、lifecycle、execution-event 回调与 UI/设置声明 SHALL 在候选准备期共同校验并原子发布。重复 key/name、未解析绑定或 schema 错误 SHALL 拒绝完整 candidate；closing SHALL 拒绝新调用、取消 owned work，并在 unload 前释放全部 delegate 和 publication root。（本 spec 里的 session 均指宿主内部的包会话 key `PackageSessionKey`，作者侧看不到。）

Timeline 的发布 SHALL NOT 走这条注册事务：外部 timeline 从 ACR 目录加载、由宿主与 rotation 分开发布，不在候选 commit 里。

#### Scenario: Authoring button 引用未知 flow
- **WHEN** candidate 的 authoring schema 引用未注册 NamedCommand
- **THEN** 完整 candidate commit 失败且当前 publication 保持不变
