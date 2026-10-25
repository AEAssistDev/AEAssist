## Context

现有 CombatRoutine 已经建立了正确的基础边界：受信任的内部 ACR DLL 通过共享 `AEAssist4.CombatRoutine.Contracts` 与宿主交互；当前实现可在 collectible ALC 中加载；`(PackageId, RotationId)` 是稳定 rotation identity，`SessionId` 标识一次加载；callback 由唯一 registry 和 `InvocationLease` 管理；每个 Update 发布不可变 `CombatFrame`；动作只能经过 scheduler、目标冻结、最终验证和 `IMemApiAction` 提交。现有 Demo 证明了最小 resolver、静态 Plan、作者设置和 execution-event 链路，但没有证明这些边界能够承载生产 Bard。该边界用于保持架构一致性和可重载性，不是针对恶意代码的安全沙箱。

Wotou Bard 的生产行为不是“每帧选一个技能”。它依赖有序 Always/GCD/oGCD resolver、来源相关 Aura、BRD gauge、未来 GCD/CD 推演、动作替换与 charge、主动停手、双插和受控三插、确认型近期使用、动态 opener/恢复 sequence、强插请求、指定目标 utility、QT/hotkey、时间轴 mutation 和重载清理。当前生产 frame bridge 的若干分区仍以默认值代表未知，Demo 的 action 集合也不足以驱动真实 action-state sampler；callback 缺少稳定调用身份，导致同一 callback 服务多个 resolver、command 或 plan step 时无法可靠定位声明、状态和诊断。

本 change 因而同时承担两项工作。第一项是把 Contracts 与宿主生产链升级到能够如实表达 Bard 决策事实和执行语义；第二项是把 `AEAssist.ACR.Demo` 从链路样例改造成单个完整、可加载、可卸载的生产 Bard package。两项必须共同验收：只扩 ABI 而没有真实 Bard 消费者，容易留下不可用的表面能力；只在 Demo 内模拟数据或绕过 scheduler，则不能证明生产架构成立。

该变更建立在现有 session、frame、target、execution、authoring 和 timeline 所有权之上，不恢复旧 AEAssist 的全局可变对象。内部 ACR 可使用共享内部 Contracts，但应通过 frame 和声明式 callback 工作，不依赖 Dalamud、Core、MemApi、游戏对象、服务定位器、可变队列或直接 Cast 能力；每帧最多一次游戏动作提交和唯一 attempt correlation 链路保持不变。禁止第二条提交路径是调度与状态一致性的架构约束，而非对不可信代码的防御。

## Goals / Non-Goals

**Goals:**

- 提升 CombatRoutine ABI major，以一次明确的破坏性迁移替换含混的旧单位、缺失身份和静态 Plan 限制；所有内部 ACR DLL 重新编译，不提供双 ABI 运行时。
- 让 production frame publication 对 availability、单位和事件历史保持真实：来源未知或采样失败时明确 unavailable/partial，不以零值、`true`、空集合或合成确认伪装可用事实。
- 由 rotation 声明 action catalog，并在 candidate publication 切换时原子配置 action-state sampler，使 resolver 只能查询已声明动作的替换后 identity、解锁、等级、冷却、charge、可施放和近期确认事实。
- 为 resolver、named command、plan activation/step、priority request、timeline registration 等调用提供稳定、纯值、session-scoped identity，使状态、诊断、异常隔离和清理可精确归属。
- 暴露可解释的 GCD/oGCD execution budget、第一/第二 weave 偏好和受宿主策略约束的三插能力，同时禁止 package 写 weave counter 或绕过 window gate。
- 保持目标一次解析和冻结：resolver/plan/priority request 可以从当前 frame 选择 current target、显式实体、party slot 或位置，但提交阶段只验证冻结的 `ObjectId`/位置，不重新解析、不 fallback。
- 将固定 Plan 升级为宿主托管的动态 opener/sequence：step 在执行时由 callback 生成，并具有 activation identity、step identity、全局 deadline、单步 timeout、retry/skip/abort policy、countdown-relative 等待以及 forced interruption 后重判。
- 提供 scheduler-backed forced/high-priority request，包括 GCD/oGCD/utility lane、来源、TTL/deadline、replacement key、取消句柄、结构化接受/拒绝/终止结果和统一最终验证。
- 扩展 Standard authoring 与 timeline，使 Bard 的 QT、歌序/持续时间、阈值、opener、自定义 opener、hotkey 和 typed timeline mutation 使用稳定 key、纯值 schema 和 rotation/session ownership。
- 将 Demo Bard 按领域模块完整实现并通过 production loader、scheduler、Simulator、确认历史和 collectible ALC 验收；覆盖 ST/AoE、DoT/Iron Jaws、songs、proc、Soul Voice、burst、potion、utility、openers、恢复 sequence、QT/hotkeys 和 Bard timeline controls。
- 让生产 Bard 代码保持简洁、优雅且高度可读：领域模块内聚，resolver 注册表驱动，共享决策使用命名清晰的纯谓词/helper，只保留必要层次与类型，并以测试和定性 code review 控制文件及函数复杂度。
- 保持热路径有界；容量稳定后 frame publication/读取维持 `0 B/update` 目标，callback 和诊断不形成旧 ALC 强引用。

**Non-Goals:**

- 不兼容加载旧 ABI major，不提供 adapter、反射 shim、旧 Slot/Sequence、`Spell.Cast()`、`Core.Me` 或 `AI.Instance.BattleData` 兼容层。
- 不复刻 Wotou Dancer；动态 Plan 能力以 Bard opener/恢复 sequence 验收，但设计应能在后续承载 Dancer dance step。
- 不引入通用 workflow engine、任意脚本执行、多个 active Plan 并发仲裁或 package 自定义 scheduler。
- 不向 package 暴露可变 action queue、weave count、attempt 状态机、对象表或 frame augmenter。
- 不把 Chat、Toast、TTS、Dalamud command、vnavmesh、RemoteControl、浏览器外链、鼠标世界坐标或移动调试纳入本次 release gate。这些属于可选宿主 integration，缺失不降低 Bard 主循环验收结果。
- 不引入任意 ImGui callback；Demo Bard 使用 Standard authoring schema。已有 FullCustom 能力不作为 Bard 对等实现依赖。
- 不设计外部 package 分发、沙箱、签名/hash/capability 信任系统、路径安全 identity 语法、目录 containment、程序集或引用黑名单扫描、callback target ALC 所有权验证、敌意结果检查，或仅为隐藏 package 值而存在的诊断 redaction。
- 不按任意行数、圈复杂度或类数量指标机械拆分 Bard；复杂度通过职责是否内聚、流程是否易读、Wotou parity 测试是否清晰来评审。

## Decisions

### 1. ABI major 一次迁移，不维持双合同

Contracts 提升 ABI major，并同步更新 package entry 所报告的 ABI identity、loader 精确共享的 Contracts assembly identity、DTO 与 callback 签名。candidate prepare 在执行 rotation callback 前验证支持的 major；major 不匹配以封闭 load reason 拒绝候选，保留当前 publication。minor 只能增加宿主可忽略的声明或具备明确默认语义的纯值字段，不得改变已有字段单位、缺失语义或 callback 行为。

这次 major 明确完成以下破坏性修改：所有时间字段以单调 `long` 毫秒并使用 `Ms` 后缀；距离为有限 yalms，角度为 radians；callback context 携带稳定 invocation identity；frame 分区使用显式 availability；action、gauge、history、encounter 和 execution budget 使用版本化纯值 schema；Plan 从预冻结静态 step 列表改为动态 step callback；intent 增加 window preference、action kind 和冻结目标所需声明。

备选方案是保留旧 ABI 并在宿主填默认值。该方案会继续把“未知”伪装成“零/空/可用”，且需要两套 callback、Plan 和 frame bridge，扩大热路径与 ALC root，故拒绝。另一个备选是每个 capability 独立增加接口版本；这会破坏当前 fluent opt-in 的简单性并制造组合矩阵，也拒绝。

### 2. Invocation identity 区分稳定声明和瞬态执行

所有可调用声明都有 rotation 内唯一、稳定、非空 key，例如 `ResolverKey`、`CommandKey`、`PlanKey`、`PlanStepKey`、`TimelineActionKey`。宿主在 candidate prepare 时复制声明、检查必填值和对应 kind 内重复，并将其组合为 `(PackageId, RotationId, DeclarationKind, Key)` 的稳定声明 identity；不规定路径安全字符语法，也不把 identity 当文件路径或安全凭据。调用 context 另带当前 `SessionId`、`ExecutionEpoch`，动态 Plan 带宿主签发且不复用的 `ActivationId`；priority request 带宿主签发 `RequestId`。这些 identity 是生命周期和诊断关联值，不表达信任或 capability。

同一个 delegate 可被多个声明复用，但 callback 必须根据 context 中的声明 identity 得知当前调用来源。诊断、禁用策略、设置 binding、timeline mutation 和 exception containment 均按声明 identity 归属，而不是按 delegate target、方法名或注册顺序猜测。resolver fault 只禁用对应 resolver；plan-step fault 只 abort 对应 activation；command fault 只拒绝该 invocation。

备选方案是给每个声明生成不稳定整数索引。索引适合宿主内部紧凑表，但无法跨 reload 对照诊断和持久化 binding，因此只可作为内部映射，不能替代公共稳定 key。

### 3. Action catalog 是 frame 能力的声明根

每个 rotation 通过 fluent operation 声明 immutable action catalog。每项至少包含稳定 `ActionKey`、原始 action/item ID、kind（GCD、oGCD、Item、Potion、Virtual）、目标约束和是否需要替换解析。相同运行时 action-state ID 在 package directory 内去重；catalog 超过 host profile 固定容量、key/ID 冲突或 kind 不合法时，整个目录 candidate prepare 失败。Bard 常量只存在于 Demo package，Core 不内置职业动作表。

candidate 私下完成 rotation、catalog 和 callbacks 的冻结与验证。publication commit 将 rotation snapshot、callback registry view 和 live sampler subscription 作为一个原子状态切换：新 frame 从切换后的完整 catalog 采样，旧 callback 不会看到新 catalog，新的 callback 也不会看到旧 sampler 表。多 rotation package 的 sampler 使用当前 selected rotation 的 catalog；selection/reload 在 execution phase 边界切换并使首个可调用 frame 与新 catalog 一致。切换期间无法取得某项事实时 action-state 分区或该项明确 unavailable，绝不填 `IsReady=true` 或零 cooldown。

Action state 同时保留 declared identity 与当前替换后的 actual identity，提供 unlock/level、cooldown remaining、max/current charges、cast/animation 信息和明确 availability。`RecentlyUsed` 只从 bounded Confirmed history 推导；Submitted 不算已使用，事件丢失时不推断确认。package 不允许按任意 ActionId 查询宿主，从而保证采样容量和成本可预测。

备选方案是在 resolver 第一次查询时懒采样任意 ID。它会产生无界表、帧内宿主查询和数据撕裂，也无法在 publication 时验证容量，故拒绝。

### 4. CombatFrame 只发布真实、同边界事实

frame builder 在一个 Update sampling cutoff 上构造 header、player、current target identity、entities、party、statuses、BRD gauge、action states、execution window、encounter 和唯一 `CombatEventBatch`。可变来源采用批量读取、generation 检查或有界重试；失败只降低对应 partition availability，不混合 generation。callback 在同一 Update 内读取同一不可变 frame，返回后不得持有集合引用。

Player/Entity/Party DTO 补齐 Bard 所需身份、职业等级、HP/MP、位置/朝向/hitbox、移动/读条/死亡/战斗、可选中/敌对、当前目标、party slot 与来源相关 statuses。Status 必须区分 source `ObjectId`，使自身 DoT、party buff 和任意来源状态不会混淆。BRD gauge 使用版本化封闭 payload，至少包含 active song、song remaining `Ms`、repertoire、Soul Voice、coda 与来源 availability；不得泄露 Dalamud gauge enum。

Encounter 分区提供 countdown remaining、combat elapsed、territory、content/duty、duty state、weather、PvP/high-end/sync 等可获得事实。单字段无法读取时使用 nullable；整个来源不存在才标记 unavailable。空敌人列表只表示来源可用且确实为空；来源失败必须是 unavailable。`InCombat=false` 只来自真实采样，不能作为 player 不存在时的 fallback。

Execution history 是有界、按 host sequence 排序的纯值窗口，区分 Submitted、Confirmed、Rejected、TimedOut、Cancelled，并携带 attempt、actual action/item、冻结 target 和时间。history 与本帧 event batch 来自同一 execution owner；overflow 显式计数和 partial 标记，不合成遗漏记录。Bard 的团辅顺序和 RecentlyUsed 只消费 Confirmed 记录。

备选方案是保持 sparse frame，再允许 callback 通过 host query 补数据。它会破坏 frame 一致性、MemApi 边界和零分配目标，故拒绝。

### 5. Execution budget 由宿主计算，intent 只表达偏好

`ExecutionWindow` 扩展为具有明确单位的只读预算：GCD duration/remaining、queue window、animation lock remaining、estimated latency、safety margin、已确认 weave 数、Submitted reservations、当前安全 weave capacity、当前 cycle/window identity，以及第一/第二 weave 是否可提交。三插不是 package 可写计数，而是 `host policy allows`、rotation declaration allows 和实时安全预算三者共同决定的结果。

Action intent 只声明 lane、window preference（任意安全窗口、第一窗口、第二窗口、后半窗口）、是否允许受策略控制的 triple weave、deadline 及 `WaitUntilNextGcd` 等执行意图。宿主可以因延迟、动画锁或 reservation 拒绝第二/第三插；不会为了满足偏好篡改观测计数。closed window 是等待，不创建 attempt；resolver 已选择后最终窗口关闭则返回稳定 blocker 并结束当前 Update。每帧最多一次 request，request true 后立即建立 reservation，直到 lock 观测或 terminal transition 释放。

`WaitUntilNextGcd` 是 Plan step 的推进约束，不是“忽略当前窗口后立即提交”；它等待 cycle identity 变化后重新调用动态 step。Virtual step 不调用游戏 API，也不伪造 attempt。Potion/Item 走同一 intent、window、target、attempt 和 confirmation 管线。

备选方案是暴露 `CanUseOffGcd` 与可写 weave count。它无法表达第二窗口和延迟安全性，并允许 package 破坏 scheduler ownership，故拒绝。

### 6. 目标在当前 frame 选择一次，并冻结到提交

`ActionTarget` 增加明确的 `CurrentTarget` 变体，因为生产 Bard 的普通攻击目标是当前玩家目标，而不是“最后选择的 hostile”。它仍是封闭纯值变体，不等于 auto-target。解析器在 callback 返回 intent 后，只读取该 callback 的当前 frame，将 `CurrentTarget`、`PartySlot`、selector 结果或显式实体冻结为具体非零 `ObjectId`；location 冻结为有限坐标。hitbox-aware circle/sector/rectangle 是 Contracts 纯函数，只读 frame DTO，排序最终以 `ObjectId` 决胜。

冻结后，priority queue、Plan 等待和 scheduler reservation 都只携带 `ResolvedActionTarget`。提交前使用 live host state 验证同一个 `ObjectId` 的存在、territory/runtime-session、可选中、敌友兼容、range、line-of-sight 和动作约束。目标消失、party slot 换人或 current target 改变均导致原目标失败，不重新解析、不选择最近敌人、不 fallback。forced interruption 后重判动态 step可以基于新 frame主动选择新目标，但旧 intent 本身不会变目标。

备选方案是在执行时保存 target selector 并再次求值。它可能让 UI 触发的指定技能打到不同实体，也使诊断无法说明当时选择，故拒绝。

### 7. Dynamic Plan 是宿主状态机，不是 package coroutine

Plan declaration 包含稳定 `PlanKey`、kind（Opener、Sequence）、activation policy、全局 deadline、默认 step timeout 和失败策略集合。Named plan、lifecycle 条件或 timeline 只能向宿主提交 `PlanRequest`；同一 selected rotation 仍最多一个 active Plan，不建立隐藏队列。宿主接受请求后签发 `ActivationId`，并持有当前 `PlanStepKey`、attempt binding、deadline、retry count 和 terminal reason。

每次 step eligible 时，宿主以当前 frame、invocation identity、activation identity 和只读 previous-step outcome 调用 package callback。callback 返回封闭的 `Wait`、`Execute`、`Complete`、`Skip` 或 `Abort` 值；因此 opener 可以在每一步读取实时 gauge、Aura、action replacement 和用户自定义 action ID，而不是在 activation 时冻结整个动作列表。package 不返回 Task、continuation、iterator 或宿主对象。

`Execute` 进入唯一 scheduler gate并绑定正常 attempt；只有 Confirmed 才完成该步。pre-submit blocker、Rejected、TimedOut 或 Cancelled 按该 step 声明的有限策略处理：在 deadline 内有限 retry、skip 或 abort。retry 不保留旧 intent/目标，下次 eligible Update 重新调用 callback并冻结新结果。forced request 抢占可提交机会时，active Plan 标记 interrupted，但不推进；下一 eligible frame 重调当前 step。Pause 冻结 plan deadline，Stop、rotation switch、session close、death 或明确 stop condition 以稳定原因取消。

Opener activation 由真实 countdown/combat edge 和 rotation 条件驱动，宿主保证一个 encounter scope 内 exact-once；countdown-relative step 使用 frame 的真实倒计时，不使用 wall clock timer。恢复 sequence 由明确 lifecycle/named/timeline request 启动。Start/stop condition 仍由 package callback读取 immutable frame，但 activation ownership 与去重在宿主。

备选方案是 package 自己维护 async coroutine。它会跨 frame 持有 context、逃离 InvocationLease、难以取消并阻止 ALC 回收。另一个备选是通用 DAG workflow；本次需求只需要单 active、顺序动态步骤，DAG 增加无必要仲裁，均拒绝。

### 8. Priority request 是有界 scheduler 输入，不是队列引用

Contracts 提供 rotation-scoped request API，仅能在有效 callback context 内提交封闭的 forced/high-priority action request。请求声明 lane（GCD、oGCD、utility）、priority class、来源 identity、TTL/deadline、可选 replacement key、action intent 和已冻结目标。宿主返回结构化 `Accepted(RequestId)` 或稳定拒绝 reason；取消只接受当前 session 所拥有的 `RequestId`，且返回 exact-once 结果。

同一 `(SessionId, replacement key)` 的新请求原子替换未提交旧请求并记录 Cancelled/Replaced；TTL 到期丢弃；reload/stop/session close 清空全部请求。forced 优先于 active Plan 和普通 resolver，但仍服从 control gate、lane/window、每帧一次提交、catalog、目标最终验证和 attempt correlation，且不能无限保留或绕过当前 Submitted reservation。high-priority 在对应 lane 的普通 resolver 前仲裁。提交前失败终止该请求，不自动替换动作；由来源 callback在后续 frame决定是否重发。

Hotkey 和 timeline action 不直接 Cast，而是通过同一 API产生带来源 identity 的请求。可变 queue collection、移除任意项和 pre-execution mutation hook 不向 package 暴露；动作修改只能通过 replacement key提交新值。

备选方案是让 hotkey 写 `NextSlot` 或共享高优先级列表。它破坏 session 清理、目标冻结和公平 deadline，故拒绝。

### 9. Standard authoring 与 timeline 共享稳定 typed state

Demo Bard 使用一个 rotation-owned state facade读取宿主发布的 immutable settings snapshot。Standard schema 增加有界 list/order、结构化 opener step/action ID、enum/select、整数/浮点阈值和 named mutation；所有字段以稳定 key、类型、默认值、范围、排序和说明声明。持久化仍由宿主按稳定 rotation identity 和 schema version 所有；candidate prepare 深冻结声明，单字段迁移/校验失败回退该字段默认值并诊断，不把 package object写入 store。

QT 是决策设置而不是 UI widget。爆发、Potion、songs、DoT、AoE、资源保留等 QT 由 UI、hotkey 和 timeline 通过同一个 typed mutation service修改，并只在下一 authoring publication/frame decision 可见，避免 callback 中途改变当前 snapshot。歌序/持续时间、Soul Voice/Proc 阈值、opener 选择和自定义 opener 同样使用结构化值，不编码为任意 JSON blob。

Hotkey declaration 包含稳定 key、binding、held/repeat policy、条件 callback和 named command/priority request target。边沿触发每次按下只执行一次；held repeat 由明确 repeat interval 和 scheduler result控制，不按每个 render frame重发。目标选择在触发 callback读取的当前 frame完成并冻结。

Timeline action/condition 是 rotation-scoped、typed 声明。Bard condition 只读 gauge、status、target、encounter 和 typed variables；action 只能 mutation设置、请求 named plan或提交 priority request。timeline activation绑定当前 SessionId/ExecutionEpoch，异常隔离于对应声明；reload、territory/runtime session切换和 stop按既有 scope规则清理 registration、activation和瞬态 `ObjectId` variable。不给 timeline反射构造 trigger、任意脚本、MemApi或服务定位器。

备选方案是把 BardSettings 作为 package JSON 全部自管。package 私有业务配置仍可存在，但 QT/hotkey/timeline共享值若不归宿主，就无法原子发布、统一 mutation和重载清理，因此生产 Bard 的这些交互值采用 Standard typed state。

### 10. Demo Bard 采用内聚、表驱动且可读的领域实现

`AEAssist.ACR.Demo` 仍只发布 package `AEAssist.ACR.Demo` 下 rotation `demo.bard`，并通过共享内部 Contracts 接入宿主。入口只组合 rotation，不承载职业算法。实现按少量内聚领域模块组织，而不是预先固定一套层级或为每个技能创建类型：

- `BardActions`：action keys、IDs、catalog、替换关系和目标约束。
- `BardSettings`：typed keys、默认值、QT、歌序/阈值、opener和自定义 opener读取。
- `BardState`：仅保存跨帧必需标量，如确认后的歌序、burst阶段和恢复标记；Reset/Exit清空，不保留 frame DTO或宿主 context。
- `Resolvers`：以有序表集中注册 Always、GCD、oGCD resolver；由意图明确的纯谓词/helper组合主动停手、ST/AoE、DoT/Iron Jaws、proc、Soul Voice、songs、团辅、血字/能力技和potion决策。
- `Targeting`：纯 frame selector与hitbox-aware AoE geometry；utility party target显式冻结。
- `Plans`：多个命名 opener、用户自定义 opener和死亡后歌曲/爆发恢复 sequence；step动态构建。
- `Requests`：Iron Jaws、Warden's Paean、utility/potion等 hotkey command到 priority request的映射。
- `Timeline`：Bard typed conditions和允许的settings/plan/request mutation。
- `Lifecycle`：Enter、Exit、Reset、BattleUpdate与execution event处理，仅使用稳定 identity和Confirmed历史更新本地状态。
- `RotationEntry`：元数据、action catalog、resolver顺序、Standard UI、plans、hotkeys、timeline和lifecycle的 fluent composition。

模块边界按行为职责形成，相关规则应就近阅读；不得出现每技能一类的爆炸式拆分。重复或跨 resolver 的判断提取为命名清晰、易测试的纯谓词/helper，单处简单判断保留在调用点。只有存在多个真实消费者时才提取通用 framework abstraction，不为假想复用增加接口、factory、wrapper 或中间层。注释只解释代码无法自行表达的战斗时序、游戏机制或 Wotou parity 原因，不复述控制流。

文件和函数必须保持可在 code review 中完整理解的有界复杂度，但不设置任意行数、方法长度或圈复杂度门槛。评审依据是职责内聚、resolver 顺序可一眼核对、谓词名称能表达意图、测试能覆盖决策边界以及改动不会迫使读者跨越无关层次。Wotou 的 resolver 优先顺序和可观察战斗结果作为基准，但不逐行移植旧全局 API。Core 不包含 Bard 特例；Simulator fixtures 负责构造确定性 BRD frame。

备选方案是在单个巨型 state 类中实现所有 callback；它会混合 catalog、resolver priority、plan 和生命周期，故拒绝。另一个备选是每技能一类或先建通用 rotation framework；前者使行为顺序碎片化，后者在没有多个消费者时增加间接层，均拒绝。

### 11. 异常、性能和 ALC 清理由同一 owner 收口

所有内部 ACR callback 继续通过唯一 invocation registry。边界捕获异常并形成有界诊断，避免 exception 对象或 delegate 引用妨碍 session 清理和 collectible reload；这属于故障隔离与生命周期正确性，不是 package 值安全 redaction。resolver 按声明策略 continue/disable；dynamic step fault abort activation；hotkey/command/timeline fault拒绝本次调用；BattleUpdate fault禁用至reload；execution-event fault丢弃通知但不改变宿主attempt terminal状态。异常不能逃出 Update或renderer。

热路径使用 candidate 时构建的紧凑索引：action catalog按ID去重，resolver按lane/priority预排序，settings key、callback ID和timeline key预映射；Update不读取磁盘、构建DI容器或按任意ID扩容。加载流程不做 forbidden assembly/reference 扫描。Frame partitions、event/history、priority requests和diagnostics均使用host profile固定capacity、稳定overflow规则和复用buffer。性能验收延续Release x64确定性profile，覆盖idle、完整Bard resolver no-decision、AoE selector、dynamic plan wait/retry、priority replacement、event correlation和diagnostics disabled；报告B/frame、mean、p95、p99，并保持稳态frame publication/读取 `0 B/update`。

session close顺序固定为：阻止新request和lease；取消priority requests、active plan和attempt；解绑timeline/hotkey/authoring publication与action sampler；清空resolver、catalog和history view；投递允许的Exit并等待已开始lease；释放callback cells、fluent frozen declarations、entry和ALC内类型引用；最后请求collectible ALC unload。make-before-break candidate失败不触碰旧sampler/publication；成功swap后旧session才按该顺序关闭。测试用弱引用和host root计数验证最终回收，GC/finalizer重试次数来自测试profile，不成为产品保证。

## Risks / Trade-offs

- **ABI major 会使所有现有 ACR 立即不兼容。** 通过明确 load diagnostic、作者迁移文档和一次性重编译降低影响；不以双 ABI 的长期复杂度换取短暂兼容。
- **真实 availability 会让此前“看似可运行”的逻辑更频繁 NoDecision。** 这是正确的保守行为；Simulator和诊断必须显示具体 unavailable partition，不能恢复乐观默认值。
- **完整 frame 和 action catalog 增加采样成本与固定内存。** 通过声明驱动、去重、固定capacity、selection时原子订阅和profile gate控制；超限在prepare阶段拒绝，不在Update中扩容。
- **动态 Plan 比静态序列状态更多。** 限制为单 active、顺序step、封闭结果和有限失败策略；不增加并行分支或package coroutine。
- **forced request 可能使普通循环或 opener 饥饿。** TTL、deadline、每session有界容量、replacement和提交后终止限制持续占用；forced仍不能绕过reservation/window，Plan每次中断后可观测并重判。
- **CurrentTarget 变体扩大现有target contract。** 它是生产主循环必要的显式来源；解析时立即冻结，因此不会引入执行时隐式retarget或fallback。
- **确认信号丢失会使 Bard 本地状态落后。** history报告partial/unavailable，attempt最终TimedOut；不根据cooldown变化猜测Confirmed。Bard必须在后续真实frame上保守恢复。
- **受策略控制三插可能在不同延迟环境表现不同。** package只能表达允许/偏好，宿主实时预算拥有最终决定；功能对等不承诺危险环境必定三插。
- **Wotou行为面很大，完整迁移容易把旧偶然耦合带入新API。** 每项能力必须映射到frame、typed state、dynamic Plan或scheduler request；无法在这些边界表达的可选integration明确排除，而不是新增服务定位器。
- **callback或静态缓存可能阻止ALC回收。** 唯一 registry、session-owned publication、及时释放异常/delegate 引用和 close root-count 测试作为 release gate；内部 ACR 不应建立未随 session 解除的跨 ALC 静态事件订阅。
- **过度拆分或抽象会掩盖 Bard 优先级并降低 parity 可审查性。** 使用少量领域模块、表驱动 resolver 顺序和共享纯谓词；以定性 review 与行为测试约束复杂度，不用任意数字指标驱动重构。

## Migration Plan

1. **冻结基线与迁移说明。** 记录当前 ABI major、Contracts public surface、production frame假值、Demo行为和ALC root基线；建立旧到新字段/单位/callback签名迁移表，并让loader对新major给出明确结果。
2. **先升级Contracts纯值模型。** 一次性加入callback identities、action catalog、真实availability、BRD gauge、encounter/history、execution budget、window preference、CurrentTarget、dynamic Plan和priority request值；删除被替代的静态Plan/含混字段，不保留compatibility overload。
3. **事务接入publication与sampler。** candidate prepare深冻结并验证catalog/callback/settings/timeline声明；selection/reload原子切换publication和action-state sampler；补齐失败candidate、multi-rotation和make-before-break测试。
4. **修复truthful frame bridge。** 从MemApi来源发布真实player/entity/party/status/BRD gauge/action/encounter/event数据，实现partition availability、overflow和防撕裂；删除所有零值、`true`、空集合的未知fallback。
5. **升级唯一execution phase。** 计算精确budget和reservation，支持window preference、Potion/Item、CurrentTarget冻结与live最终验证；扩展bounded submitted/confirmed history并保持每帧一次提交。
6. **实现dynamic Plan和priority arbitration。** 加入activation/step状态机、countdown、timeout/retry/skip/abort、interruption重判、TTL/replacement/cancel；确保pause/stop/reload/territory边界有确定terminal结果。
7. **接通authoring、hotkey和timeline。** 增加typed list/order/custom opener schema、下一publication可见的mutation、正确held/repeat语义和session-scoped Bard条件/动作；所有动作请求复用scheduler。
8. **分阶段建设Demo Bard。** 先落action catalog、状态与resolver骨架，再实现ST/AoE和DoT，随后songs/proc/Soul Voice/burst/weave/potion，再实现utility/priority hotkeys，最后实现openers、恢复sequence和timeline controls。每阶段都从production loader加载真实输出，不使用测试专用旁路。
9. **分阶段验收。** Phase A验证ABI拒绝、identity、truthful availability和catalog publication；Phase B验证Bard基础循环、主动停手、AoE geometry和冻结目标；Phase C验证双插/受控三插、Submitted reservation和Confirmed history；Phase D验证dynamic opener/countdown/retry/interruption与priority request；Phase E验证QT/hotkey/timeline和完整Wotou Bard行为矩阵；Phase F验证reload fault isolation、root清理、ALC回收和性能profile。任一阶段失败不得以optional integration替代或豁免核心结果。
10. **收尾与发布。** 更新简体中文作者迁移/架构文档、Demo说明和Simulator fixtures；运行OpenSpec strict validate、Release solution build、CombatRoutine tests、真实Demo E2E、Simulator Bard scenarios、performance profile和重复reload/unload测试。

迁移期间不同时发布旧、新execution或Plan管线。实现分支可以按上述顺序落地，但production selection只在同一提交中切到完整新ABI；否则保留旧production publication，避免callback、sampler和scheduler跨版本混用。

## Open Questions

- ABI major 的具体整数和assembly/package version如何编码，需要在实现前与当前Contracts版本策略对齐；设计结论仅要求major不匹配必定拒绝且不做运行时适配。
- host profile中action catalog、entities、statuses、history、priority requests和diagnostics的具体固定capacity，以及性能profile阈值，需要根据现有benchmark基线确定；overflow/拒绝语义已经固定，不应由阈值选择改变。
- BRD coda在目标游戏版本中的最小稳定纯值表示采用三个布尔位还是封闭bit flags，需要以不依赖Dalamud enum且可向后增加未知值为准。
- opener自动activation的encounter identity由duty pull、combat edge和countdown哪组现有事实组合，需要结合当前MemApi可可靠提供的信号确定；无可靠identity时必须显式unavailable并禁止自动exact-once activation，而不是猜测pull。
- priority forced与active Plan在同一开放window的精确仲裁顺序和每session最大连续forced次数需要profile化；无论取值如何，都必须保留forced优先、TTL有界、Plan重判和不得绕过Submitted reservation这些约束。
- Demo Bard的“Wotou功能对等”最终action ID、等级同步区间和游戏版本基线需要在实现时锁定到仓库使用的当前客户端数据版本；验收关注可观察决策能力，不承诺跨游戏版本静态ID永不变化。
