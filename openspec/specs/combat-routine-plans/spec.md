# combat-routine-plans Specification

## Purpose

规定不可变的、只能被显式请求的动作 plan，以及这些 plan 与 attempt 绑定的执行语义。

## Requirements

### Requirement: Plan 是不可变的有序序列
RotationSession SHALL 注册不可变 Plan，步骤的决策结果 SHALL 封闭为 `Wait`、`Execute`、`Complete`、`Skip`、`Abort` 五种且按声明顺序推进：`Wait` 保持当前步骤，`Execute` 提交一个意图，`Complete` 推进到下一步，`Skip` 跳过本步，`Abort` 携带 `PlanAbortReason` 终止整个 plan。Plan SHALL NOT 动态生成步骤、分支为通用工作流或自动激活。每个 `PlanDefinition` SHALL 携带自己的 `PlanStepCallback`；宿主 SHALL 按激活的 plan 直接调用它自己的回调，作者侧 SHALL NOT 在单一共享回调里按 plan 的 key 写字符串 switch 分派，也 SHALL NOT 依赖步骤 key 的前缀约定（如 `"custom."`）来区分步骤类型。`PlanStepDeclaration` SHALL 保持既有字段不变（不引入动作字段）；步骤的实际动作始终由该 plan 的回调在 `Execute` 时返回的 `ActionIntent` 决定，需要动态解析的动作（如 Bard 当前歌曲）由回调用 ACR 内部数据结构表达，SHALL NOT 使用字符串哨兵。

#### Scenario: `Wait` 条件尚未满足
- **WHEN** 激活中的 Plan 到达 `Wait` 步骤且条件为 false
- **THEN** Plan 保持该步骤，且不创建 attempt

#### Scenario: 动态动作由回调解析，不依赖哨兵
- **WHEN** 诗人起手的某个步骤需要执行当前处于激活状态的那首歌
- **THEN** 该 plan 的回调在 `Execute` 时从自己那份带类型的步骤数据里解析出歌曲动作，rotation 源码中不出现任何 `"$song"` 形式的哨兵字符串

### Requirement: 同一时刻只有一个 Plan 处于激活状态
同一 RotationSession SHALL 最多有一个激活中的 Plan。Plan 仅由显式 `PlanRequest` 启动；已有激活中的 Plan 时，新请求 SHALL 获得确定的 rejected/busy 结果，而不是自动排队或抢占。activation、当前步骤、重试状态、锁定目标与倒计时绑定 SHALL 属于当前 rotation load（宿主内部的包会话 key，作者看不到）与 execution epoch，并且在停止、重载、场景或 runtime-session 失效、owner close 时 SHALL 被取消。

#### Scenario: 激活中的 Plan 存在
- **WHEN** 另一个有效 `PlanRequest` 到达
- **THEN** 请求被拒绝且激活中的 Plan 不变

#### Scenario: 起手期间发生重载
- **WHEN** 起手序列处于激活状态时，所属的 rotation 会话被替换
- **THEN** 该 activation 被取消，它的目标与重试状态被清空，且没有任何步骤迁移到替换后的会话

### Requirement: `Execute` 步骤绑定 `ActionAttempt`
`Execute` SHALL 通过 scheduler 唯一的 submission gate 执行，并携带宿主持有的当前 activation 与步骤身份、catalog 动作、显式目标、截止时间以及重试/跳过/中止策略。关闭的执行窗口 SHALL 保持当前步骤，除非它自己的截止时间到期。请求返回 true SHALL 创建并绑定一个 `Submitted` attempt；只有 `Confirmed` SHALL 让那次执行完成。提交前的阻塞项、请求返回 false、`Rejected`、`TimedOut` 或 `Cancelled` SHALL 触发该步骤的封闭策略：从更晚的新帧开始有界重试、跳到声明的下一步，或以固定理由中止。回调返回非法结果或抛出异常 SHALL 以 `CallbackFault` Abort。暂停 SHALL 让推进停住；恢复以及每一次强制中断 SHALL 在继续提交之前用新帧重新评估当前步骤。

#### Scenario: 已绑定的 attempt 被拒绝
- **WHEN** `Execute` 绑定的 attempt 进入 `Rejected`，且该步骤的策略是 `Abort`
- **THEN** Plan 记录这个终态 attempt，并以映射出的稳定理由中止

#### Scenario: 重试策略还有余量
- **WHEN** 一次 attempt 超时，且该步骤允许再重试一次
- **THEN** Plan 保持同一份 activation 与步骤身份，递增其有界重试计数，并等到新的一帧再产出下一个意图

#### Scenario: 强制请求打断一个步骤
- **WHEN** 策略允许在某个 Plan 步骤处于激活状态时运行一次强制请求
- **THEN** Plan 不推进，并在中断之后重新评估当前步骤，不复用旧目标或旧窗口

#### Scenario: Utility Execute 绑定 attempt
- **WHEN** Plan 的 `Execute` 步骤请求 `Sprint`、`Potion` 或 `Item` 且请求返回 true
- **THEN** 步骤绑定普通 `Submitted` attempt，并仅在它 `Confirmed` 之后推进

#### Scenario: 暂停跨过 `Wait` 截止点
- **WHEN** Plan 停在 `Wait` 且暂停期间条件变为 true
- **THEN** 暂停期间不推进，恢复后的 Update 重新判断并至多推进一次

### Requirement: Plan 与 utility lane 共享执行时机
Plan 中的普通动作与 utility 动作 SHALL 分别服从其实际动作种类的 GCD/oGCD 执行窗口、每帧提交上限和当前 `Submitted` 预留。Plan SHALL NOT 因被显式请求而绕过关闭的窗口；窗口关闭属于等待且不 `Abort`。

#### Scenario: Utility lane 窗口关闭
- **WHEN** 激活中的 Plan 下一步是 `Potion` 且对应提交窗口未开放
- **THEN** Plan 保持当前步骤，不创建 attempt、不报告动作失败

### Requirement: Plan 只由 ACR 内部代码请求
`PlanRequest` SHALL 只能由 ACR 自己拥有的代码产生，来源封闭为两处：resolver 回调的 `ResolverResult.RequestPlan`，与命名 command 回调的 `NamedCommandResult.RequestPlan`。两者都按 ACR 自己的 plan key 请求自己的序列，SHALL 走普通 `PlanRequest` 的接受/拒绝规则，不提供准备/提交阶段。

外部声明的名字 SHALL NOT 指向 plan：热键与 `Button` 的 `Binding` 不存在 plan 种类，外部时间轴数据不得携带按名字请求 plan 的动作，宿主 SHALL NOT 提供"按外部名字请求 plan"的入口。**外部影响 plan 激活的唯一途径是设置（偏好）**——写一个已声明的 mutation，由 ACR 在 resolver/生命周期里读该设置后自行决定是否请求 plan。理由：plan 的步骤顺序、时机与资源取舍是 ACR 的决策结果，允许外部按名字直接请求等于让外部绕过 resolver 的优先级判断。

`NamedCommand` SHALL 仅返回 `Completed`、`Rejected`、`RequestPlan` 或 `Execute(ActionIntent)`，且 SHALL NOT 返回延迟的工作或保留回调期资源。

#### Scenario: NamedCommand 请求 Plan
- **WHEN** 回调返回 `RequestPlan`
- **THEN** 宿主按普通 `PlanRequest` 规则接受或拒绝该请求

#### Scenario: Resolver 请求自己的 plan
- **WHEN** 一条 resolver 规则命中，并为它自己声明的 plan key 返回 `ResolverResult.RequestPlan`
- **THEN** 宿主按普通 `PlanRequest` 规则接受或拒绝，plan 照常推进

#### Scenario: Command 回调请求自己的 plan
- **WHEN** 一个命名 command 的回调返回 `RequestPlan`，其中 plan key 是 ACR 自己声明的
- **THEN** 宿主按普通 `PlanRequest` 规则接受或拒绝该请求

#### Scenario: 外部数据试图命名 plan
- **WHEN** 外部时间轴 JSON 或任意热键/`Button` 绑定试图按名字请求一个 plan
- **THEN** 该名字不落到任何已宣告集合：时间轴在加载期被拒绝，绑定在冻结期被拒绝

#### Scenario: 外部通过偏好影响激活
- **WHEN** 用户配置或时间轴写入一个表示意图的已声明设置值
- **THEN** ACR 在后续 resolver/生命周期决策里读取该设置，并由自己的判断决定是否请求 plan

### Requirement: 回调复用 G2 的 `InvocationLease`
Resolver、Plan 和 NamedCommand 回调 SHALL 复用 G2 唯一 `InvocationLease` 并直接接收当前 `CombatFrame`。租约 SHALL 仅在当前回调、session、publication 和 epoch 有效；回调结束后使用 SHALL 被拒绝，帧与集合引用 SHALL NOT 跨 `Update` 保留。

#### Scenario: 回调保留租约
- **WHEN** 包在回调返回后使用租约
- **THEN** 操作失败且不创建请求或 attempt
