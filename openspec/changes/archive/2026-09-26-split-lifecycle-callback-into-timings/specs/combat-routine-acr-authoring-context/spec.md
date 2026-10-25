## MODIFIED Requirements

### Requirement: Rotation context exposes production execution services
系统 SHALL 固定 callback 签名为 `Resolver(ICombatFrame, IResolverContext)->ResolverResult`、`PlanStep(ICombatFrame, IPlanContext)->PlanStepResult`、`NamedCommand(ICombatFrame, INamedCommandContext)->NamedCommandResult`、`LifecycleNotice(ILifecycleContext)->void`、`LifecycleUpdate(ICombatFrame, ILifecycleContext)->void` 与 `ExecutionEvent(ExecutionEvent, ICombatFrame, IExecutionEventContext)->void`。**生命周期 SHALL 按时机拆成三个各自独立的回调**，SHALL NOT 再使用"单个回调 + 事件种类枚举"的形状：Enter 与 Exit 共用不收帧的 notice 签名，Update 收必非空的帧。所有 context、frame 和借用集合仅到直接 callback 返回为止；不得跨调用保存。context SHALL 只暴露 `ExecutionEpoch`、`Invocation` 和 `TryGetSetting`（后者供设置 reader 扩展方法用），以及各具体 context 自己的 `ActivationId`/`StepKey` 等成员；读设置 SHALL 用 `ReadBool`/`ReadInt`/`ReadOption` 这组扩展方法。注册 SHALL 进入当前 session 唯一 registry 并复用 `InvocationLease`；context SHALL NOT 暴露 MemApi、Core 类型、scheduler collection、通用提交或诊断 callback。strategy/timeline 未发布时 SHALL 返回 `Unavailable`（`NotPublished`）。

#### Scenario: Rotation 实现完整 combat loop
- **WHEN** ACR 注册 resolver、Plan、authoring values 和 execution-event callback
- **THEN** 它只依赖 Contracts 即可读取 frame、决策动作并观察 attempt terminal 结果

#### Scenario: Timeline 未发布
- **WHEN** package 查询当前 timeline binding 而宿主没有活动 timeline
- **THEN** context 返回 unavailable 且不创建空的平行 runtime

#### Scenario: Lifecycle 在没有 frame 的关闭阶段调用
- **WHEN** close 在 framework Update 之外投递 Exit
- **THEN** Exit 走 `LifecycleNoticeCallback`，**没有帧参数**（不是"帧为 null"——该签名根本不收帧），通知期的 `ExecutionEpoch` 为 0；Update 走 `LifecycleUpdateCallback`，其帧参数必非空；其他 callback 签名不变

#### Scenario: 只挂其中一个生命周期时机
- **WHEN** ACR 只链 `OnUpdate(...)` 而完全不声明 `OnEnter` / `OnExit`
- **THEN** 候选正常通过并加载，宿主只注册 Update 一个 cell，不要求作者为其余时机提供任何实现
