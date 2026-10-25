## ADDED Requirements

### Requirement: 时间线复用既有 session 与 InvocationLease
时间线 SHALL 绑定既有 TimelineSession。所有 package callback SHALL 经统一 registry 获取 `InvocationLease`，并在返回后释放；close/revoke 后不得开始新调用或保留 package 对象。

#### Scenario: Callback 中关闭 session
- **WHEN** callback 请求关闭自身 session
- **THEN** 当前调用返回后执行一次 deferred cleanup

### Requirement: Condition 是封闭 AST
condition SHALL 仅包含布尔组合、typed compare、event match 和 identity check，并限制节点数和深度。不得接受 script、reflection、delegate、live query 或 service provider。

#### Scenario: 时间线提供 script
- **WHEN** condition 携带 script 或 callback
- **THEN** binding 被拒绝

### Requirement: 时间线只消费当前 CombatEventBatch
condition SHALL 只读取当前 `CombatFrame` 及其中的 `CombatEventBatch`。timeline MAY 匹配 batch 中任意单条事件，包括最终状态未出现在当前 frame 中的中间事件；它不得创建、折叠或修改事件身份、顺序、去重、丢失状态或 execution 关联结果。缺失事实返回 `Unknown`，且不得实时查询其他来源补齐。

#### Scenario: Event partition 不完整
- **WHEN** matcher 依赖的事实缺失
- **THEN** condition 为 Unknown

### Requirement: Trigger 模式和重复策略封闭
trigger mode SHALL 仅为 `OnRise|WhileTrue|OnEvent`，重复策略 SHALL 仅为 `OncePerScope|Cooldown`。scope 仅绑定 TimelineSession、Combat、Encounter、Phase 或 Activation；scope 关闭时清理其 activation 和 once 状态。Cooldown 从成功发布开始计算。

#### Scenario: OncePerScope 收到重复事件
- **WHEN** 同一 scope 中多个事件满足 OnEvent
- **THEN** 只创建首个合格 activation

### Requirement: Trigger action 只有四类
action SHALL 仅为 `StrategyControlMutation`、`NamedPlanRequest`、`NamedCommandInvocation`、`TimelineVariableMutation`。NamedPlan action 是时间线唯一 plan 生产路径；Plan control 仅允许或保持 plan。

#### Scenario: Action 请求直接提交技能
- **WHEN** action 携带 action、target 或 submission payload
- **THEN** activation validation 被拒绝

### Requirement: Activation 原子发布
prepare SHALL 基于同一组版本验证全部 action 并构造完整 candidate，不产生可见副作用。commit SHALL 重新验证版本并原子发布整个 candidate；失败保持旧状态，成功后的 dispatch 或保存失败不得回滚或重放。实现不限定 pointer swap、分配或日志策略。

#### Scenario: Commit 前 publication 变化
- **WHEN** candidate 捕获的 publication 已过期
- **THEN** commit 拒绝且旧状态不变

### Requirement: Timeline variable 由本 change 拥有
`TimelineValueV1` SHALL 仅为 `Bool|Int64|FiniteDouble|Utf8String|DurationMs|Entity|StringSet`。`DurationMs` SHALL 为单调毫秒 `long`。不得包含 `Bytes`、Type 或 object graph。`Entity` SHALL 仅为 Transient；Persistent schema 使用 Entity 时 SHALL 被拒绝。activation 读取 base snapshot，自身 mutation 在成功发布后的下一 evaluation 可见。

#### Scenario: 持久化 Entity
- **WHEN** schema 将 Entity 声明为 Persistent
- **THEN** schema registration 被拒绝

### Requirement: Timeline variable 持久化可恢复
`timeline-variables.json` 的 payload、migration 和访问 API SHALL 由本 change 拥有。底层 MAY 复用共享 `AtomicJsonStore`。migration SHALL 为逐版本纯函数；加载按 main、backup、defaults 恢复，且仅保存 Persistent 非 Entity 值。

#### Scenario: Main 损坏且 backup 有效
- **WHEN** main 无效而 backup 有效
- **THEN** 加载 backup 并报告 recovery

### Requirement: Pause 与 stop 不重放
pause SHALL 抑制新 activation 发布和 dispatch，期间错过的 edge/event 不得在恢复后重放；仍为 True 且未发布的 WhileTrue MAY 在恢复后创建一次。stop SHALL 清理瞬态 timeline 状态并创建新 epoch，仅保留 Persistent variables。

#### Scenario: Pause 中收到 OnEvent
- **WHEN** pause 中事件匹配
- **THEN** 不创建 activation，恢复后也不重放
