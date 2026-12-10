# combat-routine-trigger-timeline Specification

## Purpose


规定有界的触发时间轴节点树、它的逐帧求值、激活派发，以及归时间轴所有的变量。它要说清一棵树由哪些节点组成、求值时缺事实会得到什么、命中的激活又交到了谁手里。
## Requirements

### Requirement: 时间轴是一棵有界的节点树
时间轴 SHALL 由宿主唯一 production interpreter 解释，并以一棵**节点树**表示：节点种类 SHALL 仅为 `sequence` / `parallel` / `wait` / `delay` / `loop` / `action`。声明式节点树是纯值，不含委托、服务定位符或宿主对象；认不出的节点种类 SHALL 在加载期拒绝整份时间轴。

受控 C# 脚本扩展（schema v4 `scripts[]`）只能以独立编译沙箱挂载在 `TimelineScriptHost` 上，经 `ITimelineScript` / `ITimelineScriptContext` 与 `script` 条件/动作节点交互；脚本不得直接持有宿主对象或绕过白名单。

树 SHALL 装载期编译成扁平数组并一次校验规模：节点总数 ≤ 1024、动作总数 ≤ 1024、变量数 ≤ 64、单个循环次数 ∈ {0} ∪ [1,1024]（0 表示无限）、单个延迟 ∈ [0, 3600000] 毫秒。任一超限 SHALL 整次拒绝，不扩容、不截断、不半生效。

#### Scenario: 未知节点种类
- **WHEN** 外部 JSON 的某个节点 `kind` 不在封闭集合内
- **THEN** 该次加载以 `InvalidJson` 失败，回退到无时间轴，职业循环照常运行

#### Scenario: 容量超限
- **WHEN** 编译后的节点数或动作数超过 profile 上限
- **THEN** `Publish` 返回 `CapacityExceeded`，且解释器保留的是上一份发布

#### Scenario: 无限循环没有让步点
- **WHEN** 一个 `times: 0` 的循环子树里没有任何 `wait` 或 `delay`
- **THEN** 该次发布被拒（否则一帧内会无限重入）

### Requirement: 解释是每帧重入的同步推进，不是协程
解释器 SHALL 每个已发布帧被同步推进一次，不创建异步续体、线程或定时器。推进 SHALL 只走当前活跃路径：某个节点未完成时，它后面的兄弟节点在该帧 SHALL NOT 被求值。稳态推进 SHALL 零托管分配。

阻塞型叶子（`wait` / `delay`）SHALL 在同一轮内最多完成一次；`loop` 的每一轮 SHALL 复位整棵子树后进入下一轮。两个构造的"轮"不同，SHALL NOT 混为一谈：`wait` 的电平触发语义使它的"轮"就是帧（`loop(0)[wait(C), action]` 每帧最多一次）；`delay` 是带时长的阻塞节点，"进入该节点之后经过指定毫秒"SHALL 在**每一轮**成立，所以有限循环的多个轮次 MAY 在同一帧内完成（`delay 0` 的 `times: 3` 循环 SHALL 在一帧内派发三次），而 `delay` 的 `times: 0` 循环 SHALL 仍然每帧最多一轮（否则一帧内会无限重入）。

#### Scenario: 顺序节点同帧连续执行
- **WHEN** 一个 sequence 里连续两个都无需等待的动作节点
- **THEN** 两个动作在同一次推进里按声明顺序全部入队

#### Scenario: 等待挡住后续
- **WHEN** 一个 sequence 的第二个节点是条件尚未成立的 `wait`
- **THEN** 它后面的节点在该帧不被求值，`wait` 成立的那一帧才继续

#### Scenario: 循环里的等待每帧只完成一次
- **WHEN** `loop(0)[wait(恒真), action]`
- **THEN** 每帧恰好派发一次，而不是同帧反复触发

#### Scenario: 循环里的延迟每一轮各自计时
- **WHEN** `loop(times: 3)[delay(50), action]`
- **THEN** 第 2、3 轮各自从进入该 `delay` 的时刻起算 50ms（deadline SHALL NOT 沿用上一轮那份，也 SHALL NOT 被"本帧已触发"挡下）；`delay(0)` 的同一形状则三轮都在进入的那一帧内完成

### Requirement: Parallel 的两种完成策略
`parallel` SHALL 支持 `WaitAll`（默认，全部子分支完成后整体完成）与 `FirstWins`（任一子分支完成即整体完成，其余分支作废且不再推进）。`FirstWins` 判定按子节点声明顺序；本帧已经入队的动作 SHALL NOT 回滚。

#### Scenario: WaitAll 等全部
- **WHEN** 一个分支同帧完成、另一个分支仍在等待
- **THEN** 并行节点未完成，其父节点后续的兄弟节点不被求值

#### Scenario: FirstWins 作废其余
- **WHEN** 某个分支完成并触发 `FirstWins`
- **THEN** 整体当场完成；其余分支即使条件随后成立也不再派发

### Requirement: Condition 是封闭 AST
condition SHALL 仅包含 bounded boolean composition、typed compare、event match（含 `actorDataId`）、action-state fact、versioned gauge fact、source/scope-aware status fact（`sourceStatus` / `statusByDataId`）、encounter fact、phase fact（`PhaseId` / `PhaseElapsedMs`）、entity fact、target/entity count fact、timeline variable fact、rotation 命名事实比较，以及受控脚本命名条件（`script`：`entry`）。节点数 ≤ 64、深度 ≤ 8；`all`/`any` 的操作数不能为空。

condition SHALL 只读取当前 `CombatFrame`、当次 run 的阶段状态与时间轴变量、当前 rotation 通过命名事实发布的值，以及受控脚本对当前帧的纯只读求值；不得实时查询其他来源。缺失数据或脚本未加载/已熔断 SHALL 求值为 `Unknown`，`Unknown` 永不等于 `False`，也永远不让一个 `wait` 通过。

#### Scenario: 量谱条件不可用
- **WHEN** 歌曲触发器比较 repertoire 但量谱载荷不可用
- **THEN** 条件为 `Unknown`，不会隐式走"假"那一支

#### Scenario: 事件批不完整
- **WHEN** 事件匹配依赖的事实缺失（批次非 Complete 且没有匹配到）
- **THEN** 条件为 `Unknown`

#### Scenario: ACR 还没写过那条事实
- **WHEN** `fact` 条件读一条本帧还没被写入的命名事实
- **THEN** 条件为 `Unknown`，而不是 `False`

#### Scenario: 脚本条件在未装载或熔断时返回 Unknown
- **WHEN** `script` 条件引用了脚本入口但未装载脚本或脚本熔断器已跳闸
- **THEN** 该条件求值为 `Unknown`，不会让 `wait` 通过，也不会中断声明式时间轴

### Requirement: Trigger action 只有五类
action SHALL 仅为 `NamedCommandInvocation`、`TimelineVariableMutation`、`SettingMutation`、`HotkeyInvocation`、`ScriptInvocation`。一个动作节点的全部动作 SHALL 一起入队。不得仅因 definition 缺失而静默完成。

NamedCommand SHALL 通过当前 rotation 会话的统一 named-flow dispatcher。HotkeyInvocation SHALL 通过当前 rotation 会话的统一 hotkey dispatch 路径（`BindingDispatcher`），SHALL NOT 检查 hotkey Conditions 或 enabled 状态——timeline 触发视为强制执行；运行期查不到对应 hotkey key 时 SHALL 安全跳过该次派发，不得抛异常或中断本帧。

每个 action 目标引用 SHALL 在外部 JSON 加载期对照已声明集合校验：`NamedCommandInvocationAction` 的目标名 SHALL 命中已声明的 command；`SettingMutationAction.MutationKey` SHALL 命中已声明的 `NamedSettingMutation`；`TimelineVariableMutationAction` 的变量名 SHALL 命中该 timeline 自身声明的变量；`HotkeyInvocationAction.HotkeyKey` SHALL 命中已声明的 `RotationHotkey` key；`TimelineFactCondition` 的名字 SHALL 命中当前 rotation 的命名事实声明。未命中 SHALL 在加载期被拒绝并回退（记诊断），SHALL NOT 让 rotation 候选加载失败。

#### Scenario: Timeline mutation key declared but never defined
- **WHEN** 外部 timeline JSON 引用 `SettingMutationAction("burst.on")` 但 rotation UI 未声明该 key
- **THEN** 该 timeline 在加载期被拒绝并回退，而不是运行期静默 no-op

#### Scenario: Timeline 条件引用未声明的命名事实
- **WHEN** JSON 条件里写了 `TimelineFactCondition("no.such.fact")` 但 rotation 没声明过它
- **THEN** 该 timeline 在加载期被拒绝并回退

#### Scenario: Timeline triggers hotkey binding
- **WHEN** 一个动作节点携带 `HotkeyInvocationAction("hotkey.potion")` 且它所在的路径被走到
- **THEN** 宿主经 `BindingDispatcher` 派发该 hotkey 的 binding，不看它自己的 Conditions 或 enabled 状态

### Requirement: 发布时间点原子，失败保留上一份
`Publish` SHALL 编译整棵树、校验规模与全部节点形状，**全部通过之后**才覆盖节点树、运行状态与变量。任一失败 SHALL 保持上一份发布与状态不变，调用方据此把"当前时间轴"退回空。

#### Scenario: 坏发布之后
- **WHEN** 一份结构非法的发布被 `Publish` 拒绝
- **THEN** 解释器继续按上一份发布运行

#### Scenario: 陈旧发布
- **WHEN** publication 的 owner session key 与当前包会话不一致
- **THEN** `Publish` 返回 `StaleOwner` 且不改变任何状态

### Requirement: Timeline variable 由本 run 拥有
`TimelineValue` SHALL 仅为 `Bool|Int64|FiniteDouble|Utf8String|DurationMs`。变量 SHALL 归属该次 run、并在发布与 run 复位时回到声明默认值；时间轴的动作写入 SHALL 在**下一次推进**才可见。变量名在加载期对照同一份发布的声明校验。

#### Scenario: 写入下一帧可见
- **WHEN** 一个动作节点写入变量，同一帧里后面的 `wait` 读它
- **THEN** 该 `wait` 看到的是写入前的值，写入在下一帧生效

#### Scenario: run 复位
- **WHEN** 宿主脱战或换运行时会话
- **THEN** 全部变量回到声明默认值

### Requirement: Pause 与 stop 不重放
pause SHALL 抑制推进与派发，期间错过的 edge/event 不得在恢复后重放；恢复后从原来的位置继续。这一条是结构性的：解释器只读当前帧，暂停期间根本没有观察过那些条件。

#### Scenario: Pause 中事件出现
- **WHEN** 暂停期间当前帧的事件批里出现匹配的事件
- **THEN** 不创建激活，恢复后也不重放

### Requirement: run 生命周期由战斗上下文界定
run SHALL 在"战斗相关"（`InCombat` 为真，或倒计时进行中）时启动一次；在离开战斗上下文、换运行时会话或重新发布时复位，下一次进入战斗上下文从根重新推进。两个事实都读不到时 SHALL 按"不相关"处理。

#### Scenario: 同一场战斗里不重跑
- **WHEN** 树已经推进到完成，战斗仍在继续
- **THEN** 不再产生新的派发

#### Scenario: 下一场重新开始
- **WHEN** 离开战斗后再次进入战斗
- **THEN** 树从根重新推进，变量回默认值

### Requirement: 阶段状态机与受控 C# 脚本边界
当 `schedule.phaseGraph` 存在时，`EncounterPhaseTracker` SHALL 随每帧同步推进阶段状态机，在同优先级下按声明顺序竞争转移边（FirstWins），并在同步点窗口内校准阶段时钟；`phase` 条件读取 `TimelinePhaseState`。

当文档声明了 `scripts[]` 时，宿主 SHALL 仅经白名单 `MetadataReference` 与 `TimelineScriptSecurityAnalyzer` 在加载期编译并校验 `.cs` 脚本，将其装入可回收 `TimelineScriptLoadContext`；每次回调包裹异常计数（连续 3 次或初始化 1 次异常跳闸）与单帧耗时检查（连续 5 帧 > 1.0ms 跳闸），熔断后仅停用脚本扩展，声明式时间轴与 ACR 照常运行；所有脚本输出经 `ITimelineScriptContext` 缓冲并在宿主按白名单校验后派发。

#### Scenario: 脚本异常触发熔断而不拖垮声明式时间轴
- **WHEN** 已加载的 C# 脚本在 `OnFrame` 中连续 3 帧抛出异常
- **THEN** 宿主记录告警并跳闸停用脚本扩展，声明式 `mitigationPlan` 与 `burstPlan` 以及 ACR 循环继续正常执行
