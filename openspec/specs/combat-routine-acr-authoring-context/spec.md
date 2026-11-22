# combat-routine-acr-authoring-context Specification

## Purpose

规定经 `Rotation` 链与各 `ICallbackContext` 子接口暴露给外部 ACR rotation 的宿主安全执行服务，这些服务用于生产路径。

## Requirements

### Requirement: rotation 上下文暴露生产执行服务
系统 SHALL 固定回调签名为 `Resolver(ICombatFrame, IResolverContext)->ResolverResult`、`PlanStep(ICombatFrame, IPlanContext)->PlanStepResult`、`NamedCommand(ICombatFrame, INamedCommandContext)->NamedCommandResult`、`LifecycleNotice(ILifecycleContext)->void`、`LifecycleUpdate(ICombatFrame, ILifecycleContext)->void` 与 `ExecutionEvent(ExecutionEvent, ICombatFrame, IExecutionEventContext)->void`。**生命周期 SHALL 按时机拆成三个各自独立的回调**，SHALL NOT 再用"单个回调 + 事件种类枚举"的形状：Enter 与 Exit 共用不收帧的 notice 签名，Update 收必非空的帧。所有上下文、帧与借用集合都只活到直接回调返回为止；不得跨调用保存。上下文 SHALL 只暴露 `ExecutionEpoch`、`Invocation` 与 `TryGetSetting`（后者供设置读取器的扩展方法用），以及各具体上下文自己的 `ActivationId`/`StepKey` 等成员；读设置 SHALL 用 `ReadBool`/`ReadInt`/`ReadOption` 这组扩展方法。注册 SHALL 进入当前会话唯一的注册表并复用 `InvocationLease`；上下文 SHALL NOT 暴露 MemApi、Core 类型、调度器集合、通用提交或诊断回调。strategy/时间轴未发布时 SHALL 返回 `Unavailable`（`NotPublished`）。

#### Scenario: Rotation 实现完整的战斗循环
- **WHEN** ACR 注册 resolver、Plan、authoring 值与 execution-event 回调
- **THEN** 它只依赖 Contracts 就能读取帧、决定动作，并观察 attempt 的终态结果

#### Scenario: 时间轴未发布
- **WHEN** package 查询当前时间轴绑定，而宿主没有活动的时间轴
- **THEN** 上下文返回 `Unavailable`，且不创建空的平行 runtime

#### Scenario: Lifecycle 在没有帧的关闭阶段调用
- **WHEN** close 在 framework Update 之外投递 Exit
- **THEN** Exit 走 `LifecycleNoticeCallback`，**没有帧参数**（不是"帧为 null"——该签名根本不收帧），通知期的 `ExecutionEpoch` 为 0；Update 走 `LifecycleUpdateCallback`，其帧参数必非空；其他回调签名不变

#### Scenario: 只挂其中一个生命周期时机
- **WHEN** ACR 只链 `OnUpdate(...)` 而完全不声明 `OnEnter` / `OnExit`
- **THEN** 候选正常通过并加载，宿主只注册 Update 一个 cell，不要求作者为其余时机提供任何实现

### Requirement: 执行注册是事务性的，且以会话为作用域
Resolver、Plan、Plan binding、`NamedCommand`、生命周期、execution-event 回调与 UI/设置声明 SHALL 在候选准备期一起校验并原子发布。重复的 key/name、未解析的绑定或 schema 错误 SHALL 拒绝整个候选；closing SHALL 拒绝新调用、取消它自己拥有的工作，并在 unload 之前释放全部委托与 publication root。（本 spec 里的会话均指宿主内部的包会话 key `PackageSessionKey`，作者侧看不到。）

时间轴的发布 SHALL NOT 走这条注册事务：外部时间轴从 ACR 目录加载、由宿主与 rotation 分开发布，不在候选提交里。

#### Scenario: authoring 按钮引用未知的流程
- **WHEN** 候选的 authoring schema 引用未注册的 `NamedCommand`
- **THEN** 整个候选的提交失败，且当前发布保持不变

### Requirement: authoring 值由宿主自动发布
宿主 SHALL 在每一个 Update 边界，把当前 rotation 的控件、设置与宿主偏好的纯值快照自动组合进该会话的 authoring 发布，并把同一份不可变的发布提供给本帧的决策回调。包 SHALL NOT 主动拉取可变的注册表。mutation 在提交它的回调返回之后才被校验，最早到下一个 Update 才可见；会话被替换之后，旧的 authoring 发布 SHALL 不再被接受。

#### Scenario: UI 修改 Toggle
- **WHEN** 第 N 帧的 UI 请求成功修改了作者值
- **THEN** 第 N 帧的决策仍读旧值，第 N+1 帧的回调自动读到新的发布

### Requirement: 命名输入绑定到当前的发布
plan 请求 SHALL 只经两条路径提交：resolver 返回的 `ResolverResult.RequestPlan(PlanRequest)`，或具名命令回调返回的 `NamedCommandResult.Request(PlanRequest)`；具名命令的其余结果 SHALL 只有 `Completed` 与 `Rejected`。每次调用 SHALL 解析当前的发布，并在替换、停止或关闭之后失效；调用方 SHALL NOT 提供任意动作、目标、intent 或委托。

#### Scenario: 发布在调用之前变更
- **WHEN** 调用方拿着旧的发布身份请求 plan
- **THEN** 请求被拒绝，且既不调用旧定义也不调用新定义

### Requirement: 运行时设置随作者选用的 UI 一起提供
rotation SHALL 通过链上一条 `RotationUi` 纯值声明来选用运行时控件。宿主 SHALL 把它的控件、设置与宿主偏好合并成一份不可变的逐帧视图，在下一个 Update 边界经回调上下文提供；每次回调拿到的是本帧不可变设置视图（`IReadOnlyDictionary<string, SettingValue>`）加带类型的读取器（`ReadBool`/`ReadInt`/`ReadOption`/...，读错抛 `SettingAccessException`）。

#### Scenario: Rotation 不声明 UI
- **WHEN** rotation 不链任何 UI 声明
- **THEN** 它的回调仍然可用，既没有作者控件发布，也不拉取可变的注册表
