## MODIFIED Requirements

### Requirement: 时间线复用既有 session 与 InvocationLease
时间线 SHALL 使用宿主唯一 production timeline runtime，并绑定当前 rotation publication、`TimelineSessionId` 与 execution epoch。涉及 package 的 NamedCommand/NamedPlan callback SHALL 通过 rotation session 的统一 registry 获取 `InvocationLease`；timeline SHALL NOT 创建第二 callback registry、scheduler 或动作泵。rotation 或 timeline 任一 binding 替换、close 或 revoke 后不得开始旧调用；未发布 timeline 或所需 named flow 时 SHALL 明确报告 unavailable/rejected，而非静默跳过。

#### Scenario: 当前 rotation 没有 timeline
- **WHEN** production Update 到达 timeline evaluation 阶段但没有活动 binding
- **THEN** runtime 报告 unavailable 并继续无 timeline 的职业循环

#### Scenario: Named flow 在 rotation 重载后失效
- **WHEN** activation 引用旧 rotation publication 的 NamedPlan
- **THEN** dispatch 被拒绝且不调用新旧 definition

### Requirement: Trigger 模式和重复策略封闭
trigger mode SHALL 仅为 `OnRise|WhileTrue|OnEvent`，重复策略 SHALL 仅为 `OncePerScope|Cooldown`。scope SHALL 绑定具体 `TimelineSession|Combat|Encounter|Phase|Activation` identity；scope 关闭时 SHALL 在新 scope evaluation 前清理 activation、once、cooldown 与该 scope 的 transient variables。Cooldown 从 activation 成功 commit 的单调时间开始，prepare 失败不得消费重复资格。

#### Scenario: Phase 切换
- **WHEN** 当前 Phase identity 关闭并建立下一 Phase
- **THEN** 旧 Phase activation、once/cooldown 和 transient variables 在新 Phase trigger evaluation 前失效

### Requirement: Trigger action 只有四类
action SHALL 仅为 `StrategyControlMutation`、`NamedPlanRequest`、`NamedCommandInvocation`、`TimelineVariableMutation`。NamedPlan 与 NamedCommand SHALL 通过当前 rotation session 的统一 named-flow dispatcher，并返回 Accepted、Rejected 或 Unavailable terminal 结果；不得仅因 definition 缺失而静默完成。NamedPlan action 是 timeline 唯一 plan 生产路径，Plan control 只允许或保持 plan。

#### Scenario: NamedCommand 不存在
- **WHEN** activation 引用当前 publication 未注册的 NamedCommand
- **THEN** activation prepare 失败且完整 candidate 不产生任何可见副作用

### Requirement: Activation 原子发布
prepare SHALL 基于同一 rotation publication、timeline session、execution epoch、scope 与 variable schema/storage version 验证全部 action并构造完整 candidate，不产生可见副作用。commit SHALL 在同一锁/单线程 publication point 重新验证版本、预留全部有界队列容量，并以一次原子 snapshot swap 同时入队 strategy mutation、named dispatch request 与 variable mutation；任一验证或容量失败 SHALL 全部不入队且旧状态不变。swap 后 dispatch failure 只记录 terminal outcome，不回滚或重放。

#### Scenario: Variable schema 在 commit 前变化
- **WHEN** candidate 捕获的 schema/storage version 已过期
- **THEN** 完整 commit 被拒绝，control、named request 与 variable 均保持旧状态

#### Scenario: Named request 队列容量不足
- **WHEN** activation 的其他 action 有容量但 named dispatch queue 无法预留完整数量
- **THEN** activation 的 control、named request 与 variable mutation 全部不入队

### Requirement: Timeline variable 由本 change 拥有
`TimelineValueV1` SHALL 仅为 `Bool|Int64|FiniteDouble|Utf8String|DurationMs|Entity|StringSet`。变量 SHALL 归属具体 timeline session、声明 scope 与 schema version；`Entity` SHALL 仅为 Transient，并同时绑定 territory/runtime session identity。territory、runtime session、owner timeline session 或声明 scope 失效时 SHALL 在下一 evaluation 前清除对应 Entity/Transient 值。activation 读取 base snapshot，自身 mutation 仅在原子 commit 后的下一 evaluation 可见。

#### Scenario: runtime session 切换
- **WHEN** Entity variable 的 runtime session identity 不再当前
- **THEN** 该值在 trigger evaluation 前失效且不得按 DataId 恢复
