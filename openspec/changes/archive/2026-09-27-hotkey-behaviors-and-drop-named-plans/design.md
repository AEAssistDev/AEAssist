## Context

见 `proposal.md - Why`。这里只列影响做法的现状事实：

- `BindingKind` 三档里，`Command` 与 `Plan` 都是"外部边沿 → 按名字指向宿主已登记的东西"（`BindingDispatcher.cs:43-48`）。全仓 `InvokeNamedCommand` / `InvokeNamedPlan` 的调用点只有 `BindingDispatcher` 一处，即**命名流程只能经 binding 到达**，没有第二条入口（如聊天命令、IPC）。
- 热键求值发生在 `RotationUiService.Session.EvaluateHotkeys`，它拿到的是 `HostInputState`，**没有帧**；需要帧的是它派发到的那个 handler。帧这条路本来就有：command 一直是由 `CombatRoutineService.InvokeNamedCommand` 拿 `_execution.LastFrame` 喂的（`CombatRoutineService.cs:286`），所以本次不需要给热键求值塞帧，也不需要新的每帧回调。
- `RotationUi` 在 session 建立时被 `Freeze()` 逐字段深拷贝（`RotationUiService.cs:413`），所以任何进声明的东西必须是纯值；热键表是 `static readonly`，构造时机在类加载，没有渲染上下文。
- openspec 的 MODIFIED 块要求**逐字保留现有 scenario 标题**（改标题被判定为丢 scenario，`REMOVED` + 同名 `ADDED` 也不被接受）。因此 `combat-routine-control-panel` 里两个引用了 `NamedPlan` 的 scenario 标题本次只改正文、标题留在原地——这是工具约束，不是遗漏；归档后可以手工订正标题。

## Goals / Non-Goals

**Goals**

- 热键行为的两档（声明式 / 代码）共用同一套绑定、校验、派发、消费与预算机制，不产生第二条提交路径。
- 把"外部能说什么"收紧到可校验的集合：外部只能写偏好、派发已声明的热键、提交声明式动作，不能命名 plan。

**Non-Goals**

- 热键图标面板与绑定设置界面的渲染（本次只定契约字段与它的语义，图标解析与面板渲染随面板那个 change 落地）。
- 声明式的"按条件筛目标"（`ActionTargetKind` 扩展）——本次由 command handler 满足，见 Decision 8。
- 作者可调的请求策略（TTL / 打断策略 / 优先级档位）在代码路径上的暴露，见 Decision 4。

## Decisions

### 1. 不新增第四种 binding kind；把 `Command` 升级成"可编程热键行为"

`Command` 已经是"外部边沿触发 ACR 代码"的唯一形态，加一个 `HotkeyAction` 会在作者可见面上并排出现两个语义重叠的"代码"概念——正是本次要消掉的晕。做法是扩展 `NamedCommandResult`，加 `Execute(ActionIntent)`，`NamedCommandOutcome` 加对应档位；热键声明侧一个字不用改，绑到 command 就是自定义行为。

代价要说清楚：`combat-routine-plans` 旧正文明确写过 "NamedCommand SHALL NOT 返回 intent"，这是**有意放宽**。放宽后的边界由另外两条守住——返回的必须是 catalog-backed intent，且必须经 forced request 包装进入唯一提交路径。

*备选*：新增 `BindingKind.HotkeyAction`，只给热键用。否掉——它和 `Command` 的区别只有"谁可以绑"，而 Button 迟早也想要自定义逻辑，那就得再加第五种。

### 2. plan 的请求来源收敛成"ACR 自己的代码"

删掉的是"外部**名字** → plan key"这条链：`PlanBinding`、`BindingKind.Plan`、`Rotation.PlanBindings`、`ICombatRoutineService.InvokeNamedPlan`、时间轴 `NamedPlanRequestAction`、freeze 期对 `PlanBinding.Request.PlanKey` 的校验。

保留 `ResolverResult.RequestPlan` 与 `NamedCommandResult.RequestPlan`。判据一句话：**看这个 plan key 是谁写的。** 写在 ACR 源码里的算内部；外部数据文件或外部绑定名能写进去的算外部。前者可以，后者删掉。

*备选*：连 `NamedCommandResult.RequestPlan` 一起删，外部想开 plan 只能写偏好。否掉——那会逼作者为"按一下打这段起手"造一个伪设置加代次比较，把边沿硬掰成状态；而 handler 本来就是 ACR 自己的代码，它按自己的 plan key 做决定并不违反"plan 是内部逻辑"。

### 3. 新增 `BindingKind.Mutation`，作为"外部设置偏好"的声明式形态

`Binding.Name` 指一个已声明的 `NamedSettingMutation.Key`，派发即 `ApplyMutation`——与时间轴已有的 `SettingMutationAction` 同语义、同实现（`CombatRoutineService.cs:186` 已经是这个调用）。它给热键和按钮一条**不写代码**就能表达"用户表达了某种意图"的路。

*备选*：不加，只有 command 一条路。否掉——`BardRequests` 里三个指 plan 的热键需要一个替代形态，如果唯一答案是写代码，本次就变成"删掉声明式、逼所有人写代码"。

已知局限要写进文档：mutation 只能写入固定值，不能翻转。需要"按一下切开关"的作者要么声明两个热键（开 / 关各一个值），要么写 command。

### 4. 代码路径的 intent 由宿主包装成 forced request，策略由宿主封闭

声明式模板有 8 个策略旋钮（`PriorityRequests.cs:26-37`），代码路径上没有载体。做法是宿主替它选：`PriorityClass.Forced`、宿主默认 TTL（3 秒，与 `Kit/PriorityRequests` 的模板默认一致）、打断当前 plan、来源填触发它的 binding 名。理由是用户显式按键就是 override 语义。

*备选*：把这些旋钮搬到 `RotationHotkey` 声明上，回调只负责动作与目标。更灵活，但会并排出现两套策略来源（模板一份、热键一份），作者还得理解"为什么热键上的 TTL 和模板上的 TTL 不是一回事"。本次不做，登记为非目标。

### 5. 1 秒保底放在宿主，不进声明

实现位置与 `_held` 并列：`Session` 里一张"hotkey key → 上次成功派发时刻"的表，`EvaluateHotkeys` 在候选分派前查它。

不给作者声明字段的理由：作者声明的是"我想多快重复"，保底是宿主对输入的兜底；可调就等于可以调成 0，兜底失效。与既有的 `RepeatDelayMs` / `RepeatIntervalMs` 是叠加关系而非替代——那两个管"按住时的重复节奏"，保底管"两次**成功派发**之间的最小间隔"，实际生效值取两者的大者。

一个必须写对的细节：`ConsumeOnAccepted` 下"派发被拒绝"不算成功派发，**不刷新**保底计时。否则连续的候选失败会互相把对方的等待期推后，用户猛按时表现为"完全没反应"。

### 6. `CombatOnly` 默认 true，非战斗只允许 `Command` / `Mutation`

测试型热键（打日志）必须在战斗外能按，否则作者没法验证一个热键行为。但"战斗外能提交动作"是绝不能开的门。

用 binding 种类来关门，而不是看 callback 返回了什么：种类是 freeze 期可校验的静态事实，能当场拒绝；返回值要运行期才知道，只能变成静默失败。

### 7. 图标以标识声明，不以引用声明

`IconId: uint`（0 表示由 binding 指向的动作的 `CanonicalId` 推）。契约是纯值且会被 `Freeze()` 深拷贝，宿主纹理对象进不去；热键表在类加载时构造，那一刻也没有渲染上下文。宿主侧用既有的 `IMemApiIcon.GetActionTexture` / `GetIconTexture` 解析。

### 8. 声明式条件目标（队友筛选）本次不做

`ActionTargetKind` 加一档"按条件筛友好目标"能直接在模板里写出"带负面 buff 的队友，Tank>Heal>DPS"，但它要动 `ActionTargetKind`、`ActionTargetResolver`、freeze 期校验与时间轴的目标表达，是另一块面；而且"什么算该驱散的 debuff、按什么顺序挑人"在 ACR 侧是职业知识，宿主未必该懂。

本次由 command handler 满足：Demo 把 `hotkey.wardens-paean` 从声明式模板改成 handler，作为参考实现（读帧、按角色顺序挑人、返回 `Execute`）。声明式那一档另立 change。

## Risks / Trade-offs

- [放宽 command 能提交动作后，"热键绕开 resolver"被滥用] → 返回的 intent 仍走 forced request 的完整路径：目标解析与冻结、execution window、reservation、live validation 一个不少；Forced 只是调度优先级，正文里"SHALL NOT bypass unlock/cooldown/range/window/reservation/pause/stop"原样保留。
- [`BindingKind` 与 `PlanBinding` 是公开 ABI，旧 ACR 二进制会在加载期失败] → 递增 `ContractsAbiVersion` 到 13.0 并同步 `docs/combat-routine-release-baseline.md:5`（全仓唯一写死版本号的地方）与两处测试断言；ABI 版本只作诊断，不构成加载门禁，所以真正兜底的是 freeze 期的引用校验给出的明确拒绝原因。
- [openspec 工具不允许改 scenario 标题，`combat-routine-control-panel` 会留下两个提到 `NamedPlan` 的标题] → 正文已改成不含已删除概念的说法，标题在归档后手工订正；不要为此把 scenario 拆成 REMOVED + ADDED（同名 ADDED 会被拒绝，改名则丢失历史）。
- [Demo 从"三个指 plan 的热键"改成 command 后，作者样板变长] → 三个指 plan 的热键改成绑命令、由命令按自己的 plan key 请求（是 ACR 代码在做决定，不是外部名字）；声明式那一档仍留着 4 条纯模板热键，另加 2 条写偏好的 mutation 热键，三档各自有参考实现。

## Migration Plan

按依赖顺序落地，每一步都能单独编译通过：

1. `AEAssist4.CombatRoutine.Contracts`：`BindingKind`、`NamedCommandResult`、`RotationHotkey`、删 `PlanBinding` / `Rotation.PlanBindings` / `NamedPlanRequestAction`，递增 ABI。
2. 宿主派发与校验：`BindingDispatcher`、`RotationUiService`（白名单 / 保底 / `CombatOnly`）、`Rotation.Freeze()` 交叉校验、`CombatScheduler` / `ICombatRoutineService` 删 `InvokeNamedPlan`、command intent 的请求包装。
3. 时间轴：`TimelineActions` / `TimelineJsonReader` / `TimelineInterpreter` / `EncounterTimelineLoader` 删 plan 目标。
4. Demo：`BardPlans` 去 `Bindings`、`BardRotationEntry` 注册 command、`BardRequests` 三个热键改写、新增"读帧选目标"的参考实现。
5. 测试与文档。

回滚：单一未发布 change，回滚即 revert；由于改了 ABI，回滚后必须重新构建所有 ACR 包（包与宿主同仓，无外部消费者）。

## Open Questions

- 热键面板的灰化/可用状态信号（Wotou 的 `IHotkeyResolver.Check()` 那一档）怎么做：走 `RotationFacts` 报数，还是给热键加一个可选的 readiness 事实名？留给面板那个 change 决定，不影响本次契约。
- 声明式条件目标（Decision 8）是否值得做成宿主能力，还是长期留给 ACR 代码——等 Demo 的参考实现写完，看有多少职业会重复写同一段筛选逻辑。
- **实现期间发现的相邻缺陷（不在本次范围）**：`CombatScheduler.TryActivateOpener` 遍历 `_plans.Values` 取第一份 `PlanKind.Opener` + 匹配激活策略的 plan，谁中选取决于字典迭代顺序——也就是"哪个起手被自动拉起"不由任何声明决定。这在本变更前就存在（Demo 的起手选择一直靠 plan-binding 热键绕过它），但本变更把"外部不得命名 plan"立成规则之后，它就变成了唯一的自动入口，值得单独一个 change 处理：让 ACR 从倒计时事实出发自己请求（或让 host 按声明的偏好挑），而不是让宿主猜。
