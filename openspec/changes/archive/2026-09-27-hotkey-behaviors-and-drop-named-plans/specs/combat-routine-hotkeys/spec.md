## RENAMED Requirements

- FROM: `### Requirement: Hotkey 仅绑定 NamedCommand 或 NamedPlan`
- TO: `### Requirement: Hotkey 绑定已声明的命名流程`

## MODIFIED Requirements

### Requirement: Hotkey 绑定已声明的命名流程
definition SHALL 以 `(PackageId, RotationId, hotkeyKey)` 标识，并引用当前 publication 的 `Binding`。`BindingKind` SHALL 封闭为三种：`Command`（代码决定，name 命中已声明的 `Command`）、`Mutation`（声明式偏好，name 命中已声明的 `NamedSettingMutation.Key`，派发即应用该 mutation）、`PriorityRequest`（声明式动作，name 命中已声明的模板 source key）。热键声明本身 SHALL 是纯值：SHALL NOT 携带 callback、predicate、direct action、target 或 intent。每个 hotkey 的 `Binding.Name` SHALL 在 rotation freeze 时命中对应宣告集合；未命中 SHALL 在加载期以 `InvalidDefinition` 拒绝整候选，而不是在运行期静默不分派。**不存在指向 plan 的绑定种类**：hotkey 不得请求 plan，外部影响 plan 激活的唯一途径是 `Mutation`。

#### Scenario: 注册 callback context
- **WHEN** definition 携带 predicate 或 context callback
- **THEN** 完整 transaction 被拒绝

#### Scenario: Hotkey binding name misses every declared target
- **WHEN** a hotkey declares a `Binding` whose `Name` is `"start.unknown"` and no Command, Mutation, or PriorityRequestTemplate with that name exists
- **THEN** rotation freeze rejects the candidate before publication, rather than the hotkey silently never firing

#### Scenario: Hotkey 试图绑定 plan
- **WHEN** 一个 hotkey 声明指向某个 plan key 的绑定
- **THEN** 该绑定不落到任何已宣告集合，freeze 拒绝整候选

#### Scenario: 热键绑定到 mutation
- **WHEN** a hotkey binds to a declared mutation key and the user presses the chord
- **THEN** 宿主应用该 mutation，设置值在下一次 settings snapshot 生效，热键不提交任何动作

### Requirement: Hotkey context 由宿主状态判断
宿主 SHALL 使用当前 input、focus、typing、runtime enabled/paused/stopped、combat、job、territory 与 target kind 判断 binding 是否可用。声明 SHALL 只包含宿主实际执行的封闭 context 条件；package callback、live query 及宿主无法兑现的条件字段 SHALL NOT 存在。

每个 hotkey SHALL 声明 `CombatOnly`（默认 `true`）。`CombatOnly=true` 时，仅 runtime enabled、未 pause、未 stop 且 in-combat 时可分派。`CombatOnly=false` 时在战斗外也可分派，但该 hotkey 的 binding SHALL 为 `Command` 或 `Mutation`——绑定 `PriorityRequest` 的 hotkey 声明 `CombatOnly=false` SHALL 在 freeze 期被拒绝，因此战斗外永远不会提交 game action。被抑制期间按下的键 SHALL 加入 suppressed 集合，恢复后可分派前必须 release 后再次按下。

#### Scenario: 离开战斗
- **WHEN** combat-only chord 产生 press edge 但当前不在战斗
- **THEN** 宿主不分派且该 edge 不在进入战斗后重放

#### Scenario: 战斗外按测试热键
- **WHEN** a `CombatOnly=false` hotkey bound to a `Command` receives a press edge outside combat
- **THEN** 宿主调用该 command 的 callback，callback 返回 `Completed` 时该次按键被消费，且不产生任何动作请求

#### Scenario: 非战斗热键试图绑动作
- **WHEN** a hotkey declares `CombatOnly=false` with a `PriorityRequest` binding
- **THEN** freeze 拒绝整候选

### Requirement: Priority、消费和预算由宿主限制
priority、request TTL、repeat delay/interval、每帧 evaluation、named invocation 和 priority-request 数量 SHALL 由 profile 封闭范围校验或 clamp。冲突全序 SHALL 为：priority 降序；满足条件数降序；chord modifier 数降序；chord key 数降序；`PackageId`、`RotationId`、`hotkeyKey` 按 ordinal 升序；最后 registration sequence 升序。消费仅为 `ConsumeOnDispatch|ConsumeOnAccepted`；Rejected or Unavailable under `ConsumeOnAccepted` SHALL continue to the next candidate, and one generated edge/repeat SHALL dispatch each binding at most once.

宿主 SHALL 对同一 hotkey 施加不小于 1000ms 的最小派发间隔（backstop）：距上一次**成功派发**不足该间隔时，press edge 与长按 repeat SHALL NOT 分派。被抑制的 press edge SHALL 丢弃且 SHALL NOT 排队重放——未声明 repeat 的 hotkey 因此必须 release 后重新按下。作者声明的 `RepeatDelayMs`/`RepeatIntervalMs` SHALL 只能把这个间隔拉长，SHALL NOT 缩短它。

#### Scenario: 首个 ConsumeOnAccepted 候选被拒绝
- **WHEN** 排序第一的 candidate 返回 Rejected
- **THEN** 宿主继续尝试下一候选，直到 Accepted 或预算耗尽

#### Scenario: Scheduler accepts a priority request
- **WHEN** a `ConsumeOnAccepted` action hotkey receives `Accepted` from the request scheduler
- **THEN** the input is consumed even though actual action submission may occur in a later eligible execution window

#### Scenario: 两个候选完全冲突
- **WHEN** priority 与 specificity 相同
- **THEN** 稳定 registration order 的首个候选先执行，结果不受集合迭代顺序影响

#### Scenario: 连按同一热键
- **WHEN** 用户在 1 秒内对同一 hotkey 连续产生两次 press edge
- **THEN** 只有第一次被派发，第二次被丢弃；用户必须在该间隔之外 release 后重新按下

## ADDED Requirements

### Requirement: Command 让热键行为可编程
绑到 `Command` 的热键使作者能用代码决定行为。command callback SHALL 接收当前 `ICombatFrame` 与 callback context，并 SHALL 只返回 `Completed`、`Rejected`、`RequestPlan(PlanRequest)` 或 `Execute(ActionIntent)`：

- `Execute` 允许作者读帧自算目标（如按角色顺序挑出带指定状态的队友），提交一个 catalog-backed intent；
- `Completed` 表示"已处理但故意不产生动作"（打日志、发 IPC、写命名事实），该次按键 SHALL 被消费；
- `Rejected` 表示当前不该处理，该次按键 SHALL NOT 被消费，宿主 SHALL 继续尝试同键的下一候选；
- `RequestPlan` 让 ACR 自己的代码按自己的 plan key 请求自己的序列。

宿主 SHALL 在**热键求值所在的同一次调用**内、对当前已发布的帧调用该 callback，SHALL NOT 为其引入新的每帧回调或第二条提交路径。callback SHALL 复用 resolver/plan/command 同一套 invocation lease 与错误口径（抛异常 SHALL 以稳定原因拒绝该次派发，SHALL NOT 打断宿主）。`Execute` 携带的 intent 按 priority-requests 的"代码路径 intent 包装"要求进入调度。

#### Scenario: 读帧选目标的热键
- **WHEN** 一个绑到 `Command` 的热键在按下时返回 `Execute`，其 intent 目标由 callback 从帧里算出的对象 id 给出
- **THEN** 宿主用该 intent 提交一次请求，目标解析、窗口检查与 live validation 与声明式模板完全相同

#### Scenario: 只打日志的热键
- **WHEN** callback 输出一条日志并返回 `Completed`
- **THEN** 该次按键被消费、不产生任何请求，且不因"没有动作"被视为失败

#### Scenario: callback 抛异常
- **WHEN** command callback 抛出异常
- **THEN** 该次派发被拒绝并记录稳定原因，宿主与当前帧不受影响

#### Scenario: 自定义热键拦下按键但选择不处理
- **WHEN** callback 返回 `Rejected`
- **THEN** 该按键不被消费，同键的下一候选仍有机会被派发

### Requirement: Hotkey 图标只是展示层标识
`RotationHotkey` SHALL 携带 `IconId`（`uint`，0 表示作者未指定）。宿主 SHALL 把非 0 的 `IconId` 解析为游戏图标纹理；`IconId` 为 0 时 SHALL 回退为 binding 指向的动作条目的 `CanonicalId`（仅 `PriorityRequest` 可得），两者都取不到时使用宿主占位图标。`RotationHotkey` SHALL NOT 携带纹理或宿主图形对象——图标以标识声明，纹理由宿主解析。

图标 SHALL 只是展示层事实：加载校验、freeze、派发与消费判定 SHALL NOT 因图标取不到、`IconId` 未知或在非渲染线程无法解析而失败。

#### Scenario: 作者用游戏技能图标
- **WHEN** a hotkey declares an `IconId` equal to a game action icon id
- **THEN** 宿主把它解析为该图标纹理供面板显示，解析失败只影响显示

#### Scenario: 未指定图标
- **WHEN** a hotkey declares `IconId = 0` and binds to a declared priority-request template
- **THEN** 宿主用该模板动作的规范 id 推出图标，不要求作者填任何图标字段
