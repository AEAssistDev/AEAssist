## REMOVED Requirements

### Requirement: 时间轴是一棵有界的节点树
**Reason**: 职业应对轴从声明式 JSON 节点树（`sequence`/`parallel`/`wait`/`delay`/`loop`/`action`/`scope`/`confirmed`）重构为阶段感知的受控 C# 脚本（`ITimelineJobScript` + `ITimelineJobPlan`），不再使用 JSON 行为树作为载体。
**Migration**: 通过 `.job.json` 顶层 `scripts[]` 声明受控 C# 脚本，在 `Configure(ITimelineJobPlan)` 中注册阶段、标志/整数、阶段爆发窗与监听链。

### Requirement: 解释是每帧重入的同步推进，不是协程
**Reason**: 职业应对轴不再使用基于节点树的阻塞叶子解释器，改为直接由阶段状态机与帧监听调度触发。
**Migration**: 通过 `AtPhaseTime`、`OnMechanic`、`OnBossCast`、`OnStatusApplied`、`OnCombatEvent` 与 `OnPhaseFrame` 配合 `.Run`/`.Poll` 表达时序与轮询。

### Requirement: Parallel 的两种完成策略
**Reason**: 职业应对轴不再包含 `parallel` 节点与 `WaitAll`/`FirstWins` 子树竞争语义。
**Migration**: 独立机制响应各自作为独立声明式监听注册在 `ITimelineJobPlan` 上。

### Requirement: Condition 是封闭 AST
**Reason**: JSON 条件 AST 被阶段感知注册原语与受控 C# 只读帧查询（`TimelineFrameQuery`）及 `ITimelineJobContext` 替代。
**Migration**: 原有条件由 `OnMechanic`/`OnStatusApplied`/`OnBossCast`/`OnCombatEvent` 与 `.Run`/`.Poll` 中的 `CombatFrame` 查询替代。

### Requirement: Trigger action 只有五类
**Reason**: 职业应对轴动作由 JSON `action` 节点重构为 `ITimelineWatchBuilder` 终端动作与 `ITimelineJobContext` 受控写操作，并取消 `TimelineVariableMutation` 改为类型化 `DeclareFlag`/`DeclareInt`。
**Migration**: 使用 `UseCommand`（支持 `.Confirm`）、`ApplyMutation`、`UseHotkey`、`HoldBurst`/`ReleaseBurst` 与 `SetFlag`/`SetInt`。

### Requirement: Timeline variable 由本 run 拥有
**Reason**: 无类型 `TimelineValue` 变量数组替换为强类型 `DeclareFlag` 与 `DeclareInt` 运行期状态。
**Migration**: 使用 `plan.DeclareFlag`/`plan.DeclareInt` 声明，并在回调内通过 `ITimelineJobContext` 的 `GetFlag`/`SetFlag`/`GetInt`/`SetInt` 读写。

## ADDED Requirements

### Requirement: 职业应对轴采用轻量清单与受控阶段脚本
职业应对轴 SHALL 以轻量元数据清单（仅声明 `schemaVersion`、`kind`、`id`、`title`、`territoryId`、`acrId`、`encounterId`、`encounterHash` 与非空相对 `.cs` 路径列表 `scripts[]` 等受控顶层字段）关联受控 C# 脚本，并由宿主在可回收隔离上下文中经 `ITimelineJobScript` 装载。脚本 SHALL 仅在 `Configure(ITimelineJobPlan)` 中使用以 `plan` 为根的平坦配置语句声明阶段（`Phases`）、运行期标志/整数（`DeclareFlag`/`DeclareInt`）、阶段爆发窗（`AllowBurstWindow`/`HoldBurstWindow`）与终端动作完整的监听链（`OnMechanic`/`OnPhaseEnter`/`AtPhaseTime`/`OnStatusApplied`/`OnBossCast`/`OnCombatEvent`/`OnPhaseFrame`）。

`.Run` 与 `.Poll` 传入的回调（`TimelineActionCallback` / `TimelinePollingCallback`）SHALL 仅引用当前编译程序集内的方法组，禁止内联 Lambda 或匿名方法；所有注册与上下文标识符（阶段、事件、命令、参数、设置变更、热键、确认动作键、命名事实、标志与整数名）SHALL 为编译期非空常量字符串。外部 JSON 包含遗留行为树字段、未知顶层字段或违反静态形状/安全规则的脚本时 SHALL 在加载期整份拒绝。

#### Scenario: 未知顶层字段或遗留节点树
- **WHEN** 外部职业 JSON 包含 `root`、`variables`、`rules`、`mitigationPlan`、`burstPlan`、`schedule` 或未在顶层白名单内的字段
- **THEN** 文档校验在加载期失败，回退到无职业应对轴，职业循环照常运行

#### Scenario: 脚本形状违规拒绝加载
- **WHEN** `Configure(ITimelineJobPlan)` 包含条件分支、循环、未终止的监听链、内联 Lambda 或非常量字符串标识符
- **THEN** 编译期静态分析报错并拒绝加载该脚本，不生成或污染运行时计划

#### Scenario: 热缓存命中保持静态元数据一致
- **WHEN** 同一份合法脚本在冷编译落盘后再次从内容哈希缓存加载
- **THEN** 提取得到的注册源码范围与处理函数副作用元数据与冷编译结果完全一致

### Requirement: 职业脚本动作与白名单静态校验
职业脚本触发的动作 SHALL 仅为命名命令（`UseCommand` / `InvokeCommand`，支持无参、单参数与多命名参数，且支持紧随 `UseCommand` 后的 `.Confirm(actionKey, timeoutMs, phaseBound)`）、设置变更（`ApplyMutation`）、热键（`UseHotkey` / `InvokeHotkey`）、爆发控制（`HoldBurst` / `ReleaseBurst`）以及受控运行期标志/整数写入（`SetFlag` / `SetInt`）。NamedCommand SHALL 通过当前 rotation 会话的统一 named-flow dispatcher；HotkeyInvocation SHALL 通过当前 rotation 会话的统一 `BindingDispatcher` 强制派发且不检查热键自身的 enabled/Conditions，运行期查不到对应 hotkey key 时 SHALL 安全跳过而不抛异常。

从脚本注册及处理函数传递提取的全部静态引用（命令与常量参数名、设置变更键、热键键、命名事实名）SHALL 在加载期对照当前 rotation 声明的白名单校验，标志与整数读写 SHALL 对照本脚本 `DeclareFlag`/`DeclareInt` 校验；未命中 SHALL 在加载期拒绝该脚本，SHALL NOT 让 rotation 候选加载失败。

#### Scenario: 脚本引用未声明的变更键或命名事实
- **WHEN** 职业脚本的注册链或处理函数辅助方法中引用了 rotation 未声明的 `mutationKey` 或 `fact`
- **THEN** 静态提取或加载校验在加载期拒绝该策略并记诊断，而不是运行期静默无操作

#### Scenario: 脚本触发热键忽略热键自身启停条件
- **WHEN** 监听链或处理函数触发已声明的 `hotkeyKey`
- **THEN** 宿主经 `BindingDispatcher` 派发该热键绑定，不检查其自身 Conditions 或 enabled 状态

### Requirement: 职业脚本运行期标志与整数由本 run 拥有
通过 `DeclareFlag` 与 `DeclareInt` 声明、并在回调内通过 `ITimelineJobContext` 的 `GetFlag`/`SetFlag`/`GetInt`/`SetInt` 读写的运行期状态 SHALL 归属当次战斗 run，并在计划发布与 run 复位时回到声明默认值；只读帧查询扩展 `TimelineFrameQuery` SHALL 仅读取当前 `CombatFrame` 而不缓存跨帧状态。

#### Scenario: 战斗复位恢复声明默认值
- **WHEN** 宿主离开战斗上下文或切换运行时会话
- **THEN** 全部由 `DeclareFlag`/`DeclareInt` 声明的状态回到声明默认值

## MODIFIED Requirements

### Requirement: 发布时间点原子，失败保留上一份
计划提取与绑定 SHALL 在加载期一次性完成全部脚本配置干跑、阶段声明校验、`OnMechanic`（按 `eventId`、`(phaseId, eventId)` 或 `(phaseId, actionId, occurrence)`）解析、阶段爆发窗向参考战斗时间的投影以及静态标志/整数声明校验；**全部通过之后**才替换当前生效计划与爆发时段。任一阶段存在错误诊断时 SHALL 保持上一份发布与状态不变，调用方据此把"当前职业应对轴"退回空。

#### Scenario: 坏发布之后
- **WHEN** 一份结构非法的发布（如包含未声明阶段或无法解析的 `OnMechanic`）被拒绝
- **THEN** 运行时继续按上一份有效计划运行

#### Scenario: 陈旧发布
- **WHEN** publication 的 owner session key 与当前包会话不一致
- **THEN** 发布被拒绝并返回 `StaleOwner` 且不改变任何状态

### Requirement: 阶段状态机与受控 C# 脚本边界
当 `schedule.phaseGraph` 存在时，`EncounterPhaseTracker` SHALL 随每帧同步推进阶段状态机，在同优先级下按声明顺序竞争转移边（FirstWins），并在同步点窗口内校准阶段时钟；`ITimelineJobContext.PhaseState` 读取 `TimelinePhaseState`。

当文档声明了 `scripts[]` 时，宿主 SHALL 仅经白名单 `MetadataReference`、`TimelineScriptSecurityAnalyzer` 与 `TimelineScriptShapeAnalyzer` 在加载期编译并校验 `.cs` 脚本，将其装入可回收 `TimelineScriptLoadContext`；每次回调包裹异常计数（初始化 1 次或运行期连续 3 次异常跳闸）与单帧耗时检查（连续 5 帧 > 1.0ms 跳闸），熔断后仅停用脚本执行，声明式副本时间轴与 ACR 照常运行；所有脚本输出经 `ITimelineJobContext` 缓冲并在宿主按白名单校验后派发。

#### Scenario: 脚本异常触发熔断而不拖垮声明式时间轴
- **WHEN** 已加载的职业 C# 脚本在回调中连续 3 帧抛出异常
- **THEN** 宿主记录告警并跳闸停用脚本执行，声明式副本时间轴与 ACR 循环继续正常执行

### Requirement: 策略运行状态区分触发、提交、确认与未知
策略执行 SHALL 区分监听条件成立、命令尝试提交、执行被确认和结果不可判定。`Confirm(actionKey, timeoutMs, phaseBound)` SHALL 只能紧跟在 `UseCommand` 之后调用，由静态接口契约（`ITimelineCommandConfirmBuilder`）保证无法脱离命令独立存在。只有可关联至当前策略运行与同一动作尝试的确认才能满足确认条件；旧尝试、迟到确认或不同运行代次的确认 SHALL NOT 推进当前策略。若宿主不能观察到动作因果或最终效果，包括执行历史窗口已被截断、覆盖等待起点的情况，状态 SHALL 保持未知，不得将时间经过或命令提交等同于成功。

#### Scenario: 确认属于当前动作尝试
- **WHEN** 当前运行中的 `UseCommand(...).Confirm(...)` 产生可关联的提交和确认记录
- **THEN** 仅该动作尝试进入已确认状态，不再重复等待或误报超时

#### Scenario: 迟到确认来自已结束运行
- **WHEN** 新运行已经开始后收到旧运行中动作尝试的确认
- **THEN** 新运行状态不改变，诊断可识别该确认属于陈旧尝试

#### Scenario: 确认节点无法归属到具体尝试
- **WHEN** 职业脚本尝试在未调用 `UseCommand` 的监听链上使用 `Confirm` 或传入空 `actionKey`
- **THEN** 编译期类型约束或静态分析拒绝该脚本，而不是让确认在运行期永远无法满足

#### Scenario: 确认窗口被历史截断
- **WHEN** 命令已提交，但执行历史窗口的截断已覆盖本次等待的起点，无法证明是否存在对应确认
- **THEN** 该等待报告为无法判定（未知），既不折算为已确认，也不当作普通未确认

#### Scenario: 命令提交但执行结果不可观测
- **WHEN** 命令已提交但宿主没有能关联该尝试的确认事实
- **THEN** 策略将结果保持为未确认或未知，不推断动作成功

### Requirement: 策略分支终止与运行复位语义明确
阶段监听、持续轮询（`Poll`）以及与 `UseCommand` 或 `HoldBurst` 绑定的超时与阶段绑定窗口 SHALL 表达何时因超时、阶段代次改变或运行结束而终止；终止 SHALL 阻止尚未派发的后续动作，并释放其 burst hold。可证明的阶段边界 SHALL 按阶段代次（`TransitionCount`）变化判定，退出原因 SHALL 能与超时区分；因阶段边界退出 SHALL 与超时分别计数（`PhaseBoundScopeExits`）。声明 `phaseBound: true` 的 `Confirm` 或 `HoldBurst` SHALL 只在配套副本轴存在 `phaseGraph` 时可发布；已知配套副本轴没有 `phaseGraph` 时，声明 `phaseBound: true` SHALL 被拒绝。

手动暂停期间不得补发错过的事件或监听窗口。战斗上下文结束、死亡/复活、场景切换、策略重载或所属 ACR 会话变化对策略状态的影响 SHALL 由显式生命周期策略定义；未声明为可延续的运行期状态 SHALL 在所属运行复位时清除，旧运行的等待与确认不得泄漏到新运行。

#### Scenario: 作用域超时
- **WHEN** 带有超时时间的等待或 `HoldBurst` 达到声明超时时间仍未完成
- **THEN** 该等待进入超时终态，释放关联的爆发暂缓并提供可诊断原因

#### Scenario: 阶段切换使绑定失效
- **WHEN** 带有 `phaseBound: true` 的确认、轮询或 `HoldBurst` 所处阶段结束或当前阶段身份切换
- **THEN** 该绑定按定义取消并释放爆发暂缓，不沿用旧阶段的剩余计时，退出原因记为阶段边界而不是超时

#### Scenario: 阶段绑定缺少阶段图
- **WHEN** 职业脚本声明 `phaseBound: true`，但配套副本轴没有 `phaseGraph`
- **THEN** 计划提取或加载期拒绝该脚本，而不是让阶段边界在运行期永远无法成立

#### Scenario: 新战斗运行隔离旧等待
- **WHEN** 运行生命周期事件要求复位并启动新的策略运行
- **THEN** 新运行不继承旧运行的轮询状态、标志/整数、爆发暂缓或待确认动作
