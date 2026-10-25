## ADDED Requirements

### Requirement: StrategyControl 使用封闭 payload
系统 SHALL 支持 Damage、Burst、Resource、Mitigation、TargetPreference、Plan 六类 versioned payload。未知 enum、额外字段、无类型对象和非法数值 SHALL 被拒绝。Plan 仅支持 `Allow|Hold`，不得携带 request、参数或取消偏好。

#### Scenario: Plan control 尝试创建计划
- **WHEN** Plan control 携带 request 或参数
- **THEN** 完整 control 被拒绝

### Requirement: StrategyTargetHint 不是 ActionTarget
hint SHALL 仅为 `Self|CurrentHostile|PartyRole|Entity|LocationTag` 的策略偏好，不得直接转换为 `ActionTarget`。失效 Entity hint SHALL 不可用且不得 fallback。

#### Scenario: Entity hint 过期
- **WHEN** Entity epoch 与当前 frame 不匹配
- **THEN** 偏好不可用且不改用当前目标

### Requirement: Control scope 与合并确定
control SHALL 包含宿主 ID、payload version、单一 scope、priority、replacement key、creation sequence、可选 deadline 和 provenance token。scope 仅为 `TimelineSession|Combat|Encounter|Phase|Activation`。同 family/key 先按 scope、priority、sequence 确定替换，再按各 family 的封闭规则合并；输入顺序不得影响结果。

#### Scenario: 同键竞争
- **WHEN** 输入集合迭代顺序变化
- **THEN** winner、合并值和 reason 相同

### Requirement: Provenance 是固定大小宿主 token
宿主 SHALL 签发不可由包构造的固定大小 token，字段仅为 `SessionId`、`ExecutionEpoch`、`OriginFlags`、`Capabilities`、`PolicyVersion`。派生和合并 SHALL 对 flags 与 capabilities 做 union；提交前 SHALL 校验 session、epoch 和 policy version。token SHALL NOT 包含 MAC、digest、父节点或祖先链。

#### Scenario: Policy 已变化
- **WHEN** candidate 的 policy version 不是当前版本
- **THEN** candidate 被拒绝且不得 fallback

### Requirement: Control consumption 单调
完成型 control SHALL 从 Pending 进入 Accepted、Deferred 或 terminal；terminal 状态不可改变，旧 sequence 被忽略，冲突 terminal 保留首个结果。

#### Scenario: 过期后完成
- **WHEN** Expired 后收到 Completed
- **THEN** 保留 Expired

### Requirement: StrategyControlSnapshot 是宿主纯值
snapshot SHALL immutable 并绑定 frame、publication、scope 与 policy version，不得持久化或保留 callback、frame、session、package object 或 ALC。

#### Scenario: RotationSession replacement
- **WHEN** publication version 变化
- **THEN** 旧 binding 的 control 在下一发布点失效
