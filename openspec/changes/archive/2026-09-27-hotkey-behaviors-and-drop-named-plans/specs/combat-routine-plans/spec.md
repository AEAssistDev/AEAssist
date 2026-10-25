## RENAMED Requirements

- FROM: `### Requirement: NamedPlan directly submits PlanRequest`
- TO: `### Requirement: Plan 只由 ACR 内部代码请求`

## MODIFIED Requirements

### Requirement: Plan 只由 ACR 内部代码请求
`PlanRequest` SHALL 只能由 ACR 自己拥有的代码产生，来源封闭为两处：resolver callback 的 `ResolverResult.RequestPlan`，与 named command callback 的 `NamedCommandResult.RequestPlan`。两者都按 ACR 自己的 plan key 请求自己的序列，SHALL 走普通 PlanRequest 的接受/拒绝规则，不提供 prepare/commit 阶段。

外部声明的名字 SHALL NOT 指向 plan：hotkey 与 Button 的 `Binding` 不存在 plan 种类，外部 timeline 数据不得携带按名字请求 plan 的 action，宿主 SHALL NOT 提供"按外部名字请求 plan"的入口。**外部影响 plan 激活的唯一途径是设置（偏好）**——写一个已声明的 mutation，由 ACR 在 resolver/生命周期里读该设置后自行决定是否请求 plan。理由：plan 的步骤顺序、时机与资源取舍是 ACR 的决策结果，允许外部按名字直接请求等于让外部绕过 resolver 的优先级判断。

`NamedCommand` SHALL 仅返回 `Completed`、`Rejected`、`RequestPlan` 或 `Execute(ActionIntent)`，且 SHALL NOT 返回 deferred work 或保留回调期资源。

#### Scenario: NamedCommand 请求 Plan
- **WHEN** callback 返回 RequestPlan
- **THEN** host 按普通 PlanRequest 规则接受或拒绝该请求

#### Scenario: Resolver 请求自己的 plan
- **WHEN** a resolver rule matches and returns `ResolverResult.RequestPlan` for its own declared plan key
- **THEN** 宿主按普通 PlanRequest 规则接受或拒绝，plan 照常推进

#### Scenario: Command callback 请求自己的 plan
- **WHEN** a named command callback returns `RequestPlan` with a plan key the ACR itself declared
- **THEN** 宿主按普通 PlanRequest 规则接受或拒绝该请求

#### Scenario: 外部数据试图命名 plan
- **WHEN** 外部 timeline JSON 或任意 hotkey/Button 绑定试图按名字请求一个 plan
- **THEN** 该名字不落到任何已宣告集合：timeline 在加载期被拒绝，绑定在 freeze 期被拒绝

#### Scenario: 外部通过偏好影响激活
- **WHEN** 用户配置或 timeline 写入一个表示意图的已声明设置值
- **THEN** ACR 在后续 resolver/生命周期决策里读取该设置，并由自己的判断决定是否请求 plan
