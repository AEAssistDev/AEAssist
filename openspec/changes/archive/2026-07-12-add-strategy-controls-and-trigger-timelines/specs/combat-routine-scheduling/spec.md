## MODIFIED Requirements

### Requirement: Execution owns the combat frame phase
execution subsystem SHALL 继续作为 `CombatFramePhase.Execution` 和逐帧全序的唯一 owner。既有 frame/event/attempt publication 后，timeline evaluation 与只读事件观察 SHALL 每次 Update 运行；NamedCommand/NamedPlan dispatch、Plan 和 resolver SHALL 经过 G3 execution-window gate，仅在对应 lane 开放时运行。时间线 SHALL NOT 定义第二 phase/pump、绕过窗口 gate 或直接提交动作；package callback SHALL 复用既有 `InvocationLease`。

#### Scenario: 同帧控制可见
- **WHEN** timeline activation 在 frame N 的 swap 发布 Damage Hold
- **THEN** frame N 后续 Plan/StrategyControl/resolver 阶段读取同一 snapshot version，且不存在平行时间线路径

#### Scenario: 替换改变授权义务
- **WHEN** replacement 将候选变为更敏感 actual action
- **THEN** final gate 对合并 provenance 的 actual obligation 授权，拒绝时不回退

#### Scenario: 新提交不消费当前事件
- **WHEN** activation 或 command 在 frame N 产生新的执行候选
- **THEN** 它不能消费 frame N 已冻结 batch 中用于既有 attempt correlation 的事件

### Requirement: Execution work is bounded and singly owned
trigger、activation、control、pending command/plan、每 activation action、condition AST、timeline variable 与 diagnostics SHALL 具有宿主配置的有限容量。容量在 prepare 时检查，按稳定顺序拒绝 newest，并返回封闭 `CapacityExceeded(partition)`。

#### Scenario: activation 容量耗尽
- **WHEN** 稳定排序后的合格 activation 超过每帧或会话容量
- **THEN** 较晚项被确定性拒绝且其他 execution work 不变
