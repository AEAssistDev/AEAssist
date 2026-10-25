# combat-routine-authoring-helpers Specification

## Purpose


规定 Contracts 里由宿主提供的作者工装：ACR 作者用它们替代手写的扫描与读取。每一项的失败语义因此也是契约的一部分——手写代码读错往往静默，这些具名入口读错要能被看见。
## Requirements

### Requirement: 帧查询使用宿主提供的 helper
Contracts SHALL 提供 `FrameQuery.Action(in CombatFrame, ActionCatalogKey)`（返回匹配的 `ActionStateSnapshot?`）与 `FrameQuery.Status(in CombatFrame, ulong targetObjectId, uint statusId)`（返回匹配的 `StatusSnapshot?`），使 ACR 作者不必手写每帧 O(n) 扫描。**这些 helper SHALL NOT 自己逐条扫描**：动作与状态查询 SHALL 走帧携带的查询索引，逐条扫描只作为"这一帧没有索引"时的回退（手工构造的帧、尚未装载 catalog 的帧）。索引为空是"没有索引"，SHALL NOT 被当作"查不到"。frame 参数 SHALL 是 `in TFrame` 泛型约束 `where TFrame : ICombatFrame`，使宿主握着具体 `CombatFrame` 时调用不装箱。Helper SHALL 只读取当前帧分区、遵守分区的 `Availability`（`Unavailable` 时返回 `null`），且 SHALL NOT 在返回之后保留帧、span 或任何借用引用。Contracts SHALL 另外在 `FrameQuery` 上提供这些战斗查询 helper：`ActionReady(in CombatFrame, ActionCatalogKey)` 返回 `bool`（动作可用、已解锁、可使用且 id 已解析）；`ActionReadySoon(in CombatFrame, ActionCatalogKey, long withinMs)` 返回 `bool`（动作已解锁，且剩余冷却在给定窗口之内）；`HasOwnedStatus(in CombatFrame, uint statusId)` 返回 `bool`（玩家自己身上带着由自己施加的状态）；`OwnedStatusRemaining(in CombatFrame, ulong targetObjectId, params uint[] statusIds)` 返回 `long?`（第一条匹配的、由玩家自己施加的状态的剩余毫秒数，没有则为 null）；`RecentlyUsedAction(in CombatFrame, ActionCatalogKey, long windowMs)` 返回 `bool`（动作在窗口之内已提交或已确认）；`HasAttackableTarget(in CombatFrame)` 返回 `bool`；`CountNearTarget(in CombatFrame, float radiusYalms)` 返回 `int`；`TryCurrentEntity(in CombatFrame, out EntitySnapshot)` 返回 `bool`。作者 MAY 仍然直接扫描分区，但 Demo 参考 rotation SHALL 在每一次按 key 的动作、状态、目标与历史查询上都用这些 helper。原先叫 `FrameFind` 的类型已改名为 `FrameQuery`；旧名字 SHALL NOT 出现在新代码里。

**`OwnedStatusRemaining` SHALL 额外提供 1 个与 2 个状态 id 的零分配重载**，使"双 DoT 一族的新旧 id"这类调用不必经 `params` 分配数组；`params` 重载 SHALL 保留但只用于三个及以上 id 的非热路径。它的宿主实现 SHALL 把"施加者是自己"放进扫描条件里（先取首条再判施加者会漏掉玩家自己那条——同一对 `(目标, 状态)` 允许有多条，别人施加的可能排在前面），并在有索引时沿同键链走到底。**规格与实现不得再互相矛盾**：既要求"Demo 的每次 keyed 查询都走这些 helper"、又让 helper 每次调用分配一个数组，等于逼作者二选一。Demo SHALL NOT 为绕开这条 helper 的分配而保留私有扫描。

#### Scenario: 分区不可用时查动作状态
- **WHEN** resolver 在 `ActionStates` 分区为 `Unavailable` 时调用 `FrameQuery.Action`
- **THEN** helper 返回 `null`，resolver 把该动作当作未就绪，而不是去扫一个空 span

#### Scenario: 作者删掉手写扫描
- **WHEN** Demo 的 resolver 原先调的是一个私有的 `Ready(frame, "iron-jaws")` helper
- **THEN** 迁移之后它调用 `FrameQuery.ActionReady(frame, BardActions.IronJawsKey)`，那个私有扫描 helper 已删除

#### Scenario: 作者检查玩家状态
- **WHEN** resolver 要检查玩家身上有没有鹰眼 buff
- **THEN** 它调用 `FrameQuery.HasOwnedStatus(frame, BardActions.HawksEyeStatus)`，而不是手写一次 span 扫描

#### Scenario: 双 DoT 刷新窗口的判断不分配
- **WHEN** 一条规则用两个状态 id 调 `OwnedStatusRemaining`（如烈毒咬箭与烈毒咬箭一族）
- **THEN** 调用绑到 2 个 id 的零分配重载，每次 Update 的托管分配为 `0 B`

#### Scenario: 玩家施加的状态排在别人之后
- **WHEN** 同一对 `(目标, 状态)` 有多条，别人施加的那条槽位更小
- **THEN** `OwnedStatusRemaining` 仍能找到玩家自己施加的那条并返回其剩余时间，而不是报 null

#### Scenario: Demo 不再有绕开 helper 的私有扫描
- **WHEN** 审查者搜索 Demo 源码里直接遍历 `frame.Statuses.Span` 的私有 helper
- **THEN** 不存在这类为规避 `params` 分配而保留的扫描

#### Scenario: 手工构造的帧照常查询
- **WHEN** 测试用 `default(CombatFrame) with { ActionStates = ... }` 造一张没有索引的帧并查询
- **THEN** helper 回退逐条扫描并给出正确结果，不会因为"没有索引"而报查不到

### Requirement: 形状判定用形状值而不是圆形近似
Contracts SHALL 在 `Geometry/` 下提供一组"冻结在世界空间"的形状值类型（`AoeCircle`/`AoeDonut`/`AoeCone`/`AoeDonutSector`/`AoeRect`/`AoeCross`/`AoeCapsule`），每个形状自带原点与朝向，且 SHALL 只实现一个到边界的有符号距离 `Distance(Vector3)`（负值在形状内部，参数非法或点非有限时返回 NaN）。其余语义 SHALL 由 `AoeShapeExtensions` 的泛型扩展对全族只声明一次：`Contains<TShape>(TShape, Vector3)`、`Contains<TShape>(TShape, in EntitySnapshot)`、`TryDistance<TShape>(TShape, in EntitySnapshot, out float)`，并满足 `Contains(p) ⟺ Distance(p) <= 0`。形状的半径 SHALL 从形状自身原点算起，不含被判定实体以外的 hitbox。朝向 SHALL 用游戏约定（朝向 `f` 对应方向 `(sin f, 0, cos f)`，即 `Atan2(d.X, d.Z)`），与 `EntitySnapshot.FacingRadians` 直接兼容。判定 SHALL NOT 分配：泛型参数 SHALL 约束为 `struct, IAoeShape`，实现 SHALL NOT 引入每帧闭包、`params` 或接口装箱。矩形/十字一类由半平面取 max 组合出来的形状，其**外部距离**在拐角区域 SHALL 被文档标记为保守下界，不得对外宣称是精确 SDF。**形状 SHALL 按技能声明，SHALL NOT 按职业或全局共用一组参数**：同一职业的不同 AoE 技能形状不同（锥形、目标中心圆、直线矩形），拿一个形状套所有技能既会把打不到的单位算进来，也会漏掉打得到的。调用方可空地传入形状以表达"这次判不了"（读不到位置等），此时 SHALL 退回保守结论而不是猜一个形状。

#### Scenario: 作者判断这一发 AoE 的收益
- **WHEN** 作者要判断"现在放这发锥形 AoE 能打到几个敌人"
- **THEN** 他构造一个带原点与朝向的 `AoeCone` 并调用 `FrameQuery.CountHostileHits(frame, cone)`，得到按真实形状（含实体 hitbox，相切算命中）统计的敌对数量，而不是拿"目标周围多大范围"的圆形近似去数

#### Scenario: 形状参数非法
- **WHEN** 形状以负半径、非有限朝向或越界半角构造
- **THEN** `Distance` 返回 NaN、`Contains` 恒为 false，不拿非法参数编一个"命中"出来

#### Scenario: 实体位置或 hitbox 读不到
- **WHEN** 被判定的实体没有位置或没有 hitbox 半径
- **THEN** `Contains` 与 `TryDistance` 都返回 false，该实体不计入命中数，而不是被当成零半径实体混进计数

#### Scenario: 路径面积为零的判定不进热路径
- **WHEN** benchmark 在容量稳定后测量 AoE geometry profile
- **THEN** 每个实体一次的 `Contains` 判定为 `0 B` 托管分配

#### Scenario: 同一职业的两个 AoE 技能形状不同
- **WHEN** 一堆敌人聚在目标周围、却全部落在玩家背后
- **THEN** 按"目标中心圆"判定的技能把它们计入命中并判成 AoE，而按"玩家面前锥形"判定的技能不计入并退回单体

#### Scenario: 形状所需的位置读不到
- **WHEN** 判定所需的位置（比如目标位置）读不到，调用方传入了空形状
- **THEN** 判定退回保守结论（单体），而不是用一个缺参数的形状继续算

### Requirement: 插槽时机显式声明，不推导
Contracts SHALL NOT 提供任何推导插槽时机的 helper（原来的 `ExecutionWindowExtensions.PreferWeave` 已删除）。`WeaveTiming` SHALL 由作者按动作语义显式声明：默认 `Asap`（有位置就放），爆发类 buff 才标 `SecondHalf`（等后半窗口）。作者侧代码 SHALL NOT 替调用方重新推导时机开关，也 SHALL NOT 把容量或三插资格混进时机值：这些 SHALL 来自 `ExecutionWindow`（`AllowedWeaves`/`RemainingWeaveCapacity`/`SecondHalfOpen`）或宿主策略，而不是作者的时机声明。

#### Scenario: 作者声明爆发窗意图
- **WHEN** Demo 的爆发 resolver 想在第二半窗口放猛者强击
- **THEN** 它用 `IntentBuild.Ogcd(key, WeaveTiming.SecondHalf)` 显式构造这个意图

#### Scenario: 普通能力技不写时机
- **WHEN** resolver 提交一个普通能力技，期望一有槽位就放
- **THEN** 它调用 `IntentBuild.Ogcd(key)`，时机参数完全不出现

#### Scenario: 规则不再决定第三插
- **WHEN** 宿主策略允许三插，而 resolver 提交一个普通能力技
- **THEN** 意图上不带第三插声明；容量由宿主提交门裁决

### Requirement: 类型化设置读取使用按 kind 划分的宿主 helper
Contracts SHALL 在 `AEAssist4.CombatRoutine.Contracts.Authoring` 命名空间（静态类 `CallbackContextSettingsExtensions`）提供一组 `ICallbackContext` 扩展方法：`ReadBool`→`bool`、`ReadInt`→`long`、`ReadFloat`→`double`、`ReadString`→`string`、`ReadOption`→`string`、`ReadStringList`→`IReadOnlyList<string>`、`ReadSteps`→`IReadOnlyList<CustomOpenerStep>`。它们 SHALL **恰好一对一**对应 `SettingValueKind`（Bool / Int64 / FiniteDouble / Text / OptionKey / OrderedUniqueList / CustomOpenerSteps）；类型由方法名决定，作者不传 kind，也 SHALL NOT 有 fallback 参数。严格一对一：`ReadString` 只接受 `Text`，Select 控件必须用 `ReadOption`。key 没声明过、或 reader 与控件类型对不上 SHALL 抛 `SettingAccessException`（携带 `Key`/`Expected`/`Actual`），SHALL NOT 静默回退。理由：宿主对每个声明过的 key 都保证有值——`RotationUiService` 建 session 时 `Reconcile` 会给每个非 button 控件填声明里的 `DefaultValue`（配置文件缺失/损坏/类型不符也回落到它），且建 session 时就校验过 `DefaultValue` 的 kind 与控件类型匹配——所以这两种错只可能是作者写错。副作用：作者新增一条设置读取，SHALL 同步在 `RotationUi` 里声明该 key，否则调用时会抛。`ICallbackContext` SHALL 只暴露 `ExecutionEpoch`/`Invocation`/`TryGetSetting`（最后一个供扩展方法用，作者 SHALL NOT 直接调）。Demo 参考 rotation SHALL 用这些 helper 替代五个几乎重复的 reader 方法。

#### Scenario: 读一个没声明过的 key
- **WHEN** resolver 对一个从未在 `RotationUi` 里声明过的 key 调用 `ReadBool("nope")`
- **THEN** 该调用抛 `SettingAccessException`，`Key = "nope"`、`Actual` 为 null，而不是静默返回兜底值

#### Scenario: 用错 reader 读 Select 控件
- **WHEN** resolver 用 `ReadString` 读一个 Select 控件（`OptionKey`）
- **THEN** 该调用抛 `SettingAccessException`，携带 `Expected = Text` 与 `Actual = OptionKey`

#### Scenario: 作者使用匹配的 reader
- **WHEN** resolver 用 `ReadBool` 读一个已声明的 Toggle
- **THEN** 它直接拿到当前值，自己的代码里没有兜底分支

### Requirement: 意图构造使用宿主 helper
Contracts SHALL 提供一个名为 `IntentBuild` 的静态类：`Gcd(ActionCatalogKey key, ActionTarget? target = null)` 返回带 `ActionKind.Gcd`/`ActionLane.Gcd`/`CurrentTarget` 的 `ResolverResult.Execute(...)`，`Ogcd(ActionCatalogKey key, WeaveTiming weave = WeaveTiming.Asap, ActionTarget? target = null, ConfirmPolicy confirm = ConfirmPolicy.AwaitServer)` 返回带 `ActionKind.Ogcd`/`ActionLane.Ogcd` 的 `ResolverResult.Execute(...)`，`Potion(ActionCatalogKey key, WeaveTiming weave = WeaveTiming.Asap)` 返回带 `ActionKind.Potion`/`Self` 的 `ResolverResult.Execute(...)`。时机 SHALL 默认 `Asap`，使普通能力技不需要时机参数；`HoldGcdCycle` SHALL NOT 支持通过这些 helper 设置（那是 plan 步骤自己构造意图时的事），容量 SHALL NOT 出现在意图上（plan 的步骤布局即容量声明，常规决策按宿主配置）。Demo 参考 rotation SHALL 用 `IntentBuild` 而不是私有的 `Gcd()`/`Ogcd()`/`Potion()` helper。

#### Scenario: 作者构造一个 GCD 意图
- **WHEN** resolver 决定打强力射击
- **THEN** 它调用 `IntentBuild.Gcd(BardActions.HeavyShotKey)`，而不是手工构造 `new ActionIntent(...)` 或一个私有包装

#### Scenario: 作者构造一个普通能力技意图
- **WHEN** resolver 决定用一个普通 oGCD
- **THEN** 它调用 `IntentBuild.Ogcd(BardActions.BloodletterKey)`，意图携带 `Weave = Asap`

### Requirement: 热键组合键使用具名虚拟键常量
Contracts SHALL 提供具名虚拟键（VK）常量，放在名为 `VirtualKeys` 的静态类里（例如 `VK_J`、`VK_P`、`VK_M`），使 ACR 作者不必传裸的整数键码。这些常量 SHALL 是 `const int` 字段，其值就是底层的 VK 键码，且 Demo 参考 rotation 里构造 `RotationHotkey.DefaultChord` 时 SHALL 按名字引用它们。原先叫 `HotkeyKeys` 的类型已改名为 `VirtualKeys`；旧名字 SHALL NOT 出现在新代码里。

#### Scenario: 作者声明一个默认热键组合键
- **WHEN** Demo 声明一个原先写成 `new HotkeyChord(74, ...)` 的热键
- **THEN** 迁移之后它引用 `VirtualKeys.VK_J`，rotation 源码里不再出现裸的整数键码

### Requirement: helper 文件按模块命名
Contracts 的作者工装 SHALL 按用途分类暴露，不设一个包罗万象的通用工具类：帧数据查询、意图构造、设置读取、虚拟键常量各有自己独立的 API 面。作者按用途就能找对地方，不必猜一个万能类的名字。时机推导不提供扩展——插槽时机由作者显式声明，没有可推导的默认值。

#### Scenario: 作者查找帧查询 helper
- **WHEN** 作者要找动作状态查询函数
- **THEN** 他找到的是 `FrameQuery.Action()` 这个按用途划分的入口，而不是一个包罗万象的通用 helper 类型

### Requirement: 派生量由宿主 helper 统一计算
Contracts SHALL 在 `FrameQuery` 上为"从帧内已有字段算得出来"的量提供宿主 helper，使作者不必各自重写一遍、也不至于同一个量在同一个包里出现两种算法：血量/魔力百分比（player、party member、entity 三组重载）、hitbox-aware 距离（中心距减去双方 hitbox 半径，下限 0）、队友快照到实体快照的反查（按 `ObjectId`），以及"该对象身上有没有可驱散的状态"（按帧内 `CanDispel` 事实，使驱散类判定不需要作者维护状态 id 表）。这些 helper SHALL 是 `in TFrame` 泛型静态纯函数（`where TFrame : ICombatFrame`），SHALL NOT 分配，SHALL NOT 保留帧、span 或任何借用引用；它们 SHALL NOT 引入新的帧字段——派生量不是新事实，占用 ABI 字段会让契约面变宽并模糊"谁是权威"。

"可驱散"判定 SHALL 只认 `CanDispel` 为 `true` 的状态：为 `false` 与读不到（`null`）都 SHALL 当作"不是可驱散减益"，使"标记读不到"不会被当成"可以驱散"。

百分比语义 SHALL 定死：最大值为 `null`、`0` 或负时返回 `null`（该事实不可计算），而不是 `0`——`0` 会被读成"濒死"。返回值 SHALL 是 `int?`（0-100，向下取整），与作者拿它比阈值的使用方式一致，避免浮点比较的隐式约定。

#### Scenario: 作者判断血量比例
- **WHEN** 一条规则要判断玩家或某个队友的血量是否低于某个百分比阈值
- **THEN** 它调用 `FrameQuery.HpPercent` 得到 `int?`，不再自己从 `CurrentHp` / `MaxHp` 手算，且同一包内不会出现两种算法

#### Scenario: 血量不可计算时不假装成 0%
- **WHEN** 快照上 `MaxHp` 缺失或为 0
- **THEN** `HpPercent` 返回 `null`，作者据此跳过该目标，而不是得到一个会被读成"濒死"的 `0`

#### Scenario: 距离按 hitbox 算
- **WHEN** 作者要判断"离这个队友够不够近"
- **THEN** helper 用双方 hitbox 半径修正中心距（下限 0），与 `Geometry/` 的形状判定口径一致，作者不需要自己减半径

#### Scenario: 驱散类判定不需要状态 id 表
- **WHEN** 一条规则要挑"身上带着可驱散减益的队友"作为施放目标
- **THEN** 它用帧内的可驱散事实判定，不在包里维护"每个副本要挡哪些状态 id"的表；读不到该标记的状态一律按"不是可驱散减益"处理

### Requirement: 量谱派生计数由宿主 helper 统一计算

量谱里"数一数有几个"这类量（诗人已持有的尾声数、武士已集齐的印数、武僧已获得的兽形查克拉数）SHALL 由 `FrameQuery` 上的纯函数 helper 提供，SHALL NOT 让每个作者自己写一遍，也 SHALL NOT 占用帧上的 ABI 字段——派生量不是新事实。

这些 helper SHALL 是 `in` 泛型静态纯函数、SHALL NOT 分配、SHALL NOT 保留帧或其借用引用。宿主内部已有的同口径推导 SHALL 改为复用同一个 helper，使同一个量在仓里只有一处算法。

#### Scenario: 作者要数尾声

- **WHEN** 一条时间轴条件或规则要判断玩家当前持有几个尾声
- **THEN** 它调用 helper 得到计数，不再自己逐个槽位写三目表达式

#### Scenario: 同一个量不再有两种算法

- **WHEN** 审查者搜索"尾声计数"的计算点
- **THEN** 只有 helper 一处，宿主内部原先手写的那份已改为调用它
