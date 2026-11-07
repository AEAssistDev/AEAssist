# combat-routine-targeting Specification

## Purpose


规定 CombatRoutine 封闭的动作目标、锁定解析、执行错误与几何契约。要判定的是"一个意图可以指向哪几类目标、解析之后还重不重选、射程与视线这两类失败分不分得开"。
## Requirements

### Requirement: ActionTarget 只支持封闭显式变体
公共 `ActionTarget` SHALL 只包含 `Self`、`CurrentTarget`、`LastSelectedHostile`、`LastSelectedPartyMember`、`LastSelectedFriendly`、`PartySlot`、`ObjectId` 和 `Location`。`CurrentTarget` SHALL 只从 callback 当前的 `CombatFrame` 解析；被显式指定的实体 SHALL 用 `ObjectId` 表达。它 SHALL NOT 包含"目标的目标"、auto-target、fallback、predicate、callback 或宿主对象。

`PartySlot` 的槽位编号 SHALL 是 **1-based（1..8）**，与帧内 `PartyMemberSnapshot.Slot`、小队列表的槽位口径以及"单人时以玩家自身作为 1 号成员兜底"的既有行为一致；`0` SHALL NOT 表示任何槽位。契约在 `PartySlot`、`ActionTarget.ForPartySlot` 与 `PartyMemberSnapshot.Slot` 上的文档 SHALL 一致地写明这条，使作者按文档传值即可命中。

#### Scenario: 检查目标模型
- **WHEN** contract test 反射目标变体
- **THEN** 只存在规定的显式变体

#### Scenario: 解析当前目标
- **WHEN** 一个诗人 intent 用 `CurrentTarget`，而帧里当前目标的 `ObjectId` 非零
- **THEN** 解析在调度或提交之前就锁定这个确切的 `ObjectId`

#### Scenario: 当前目标来源不可用
- **WHEN** 一个诗人 intent 用 `CurrentTarget`，但帧的目标分区不可用
- **THEN** 解析返回 `SourceUnavailable`，也不去查宿主的实时目标选择

#### Scenario: 槽位编号从 1 数起
- **WHEN** 一个 intent 用 `ForPartySlot(1)`，而帧内 1 号槽位上有队友
- **THEN** 解析命中该队友；换成 `ForPartySlot(0)` 时解析报 `TargetMissing`，不会静默落到任何成员上

### Requirement: ResolvedActionTarget 锁定解析结果
目标解析 SHALL 只读取 callback 直接收到的当前 `CombatFrame`，并只锁定 `ObjectId` 或有限位置；`CurrentTarget` 和 `PartySlot` SHALL 锁定解析时 entity/occupant 的 `ObjectId`。`ObjectId` 值 `0` SHALL 表示缺失/非法身份，不得表示 self、current target 或自动选择。提交前 SHALL 直接以当前 live 宿主对象表最终验证同一非零 `ObjectId` 的存在、可用性、hitbox-aware geometry 和动作约束；失败 SHALL NOT 重新解析 current target/槽位、恢复为 frame 对象或选择替代目标。位置目标 SHALL 最终验证数值有限且符合动作约束。

#### Scenario: PartySlot 解析后换人
- **WHEN** 原 occupant 离开且槽位被另一实体占用
- **THEN** 原 `ObjectId` 验证失败且不指向新 occupant

#### Scenario: 解析之后当前目标变了
- **WHEN** 诗人在解析 `CurrentTarget` 之后、提交之前换了目标
- **THEN** 最终验证仍然只针对锁定的原始 `ObjectId`，绝不替换成新目标

#### Scenario: 显式 ObjectId 为零
- **WHEN** package 提交 `ActionTarget.ObjectId(0)`
- **THEN** 解析返回 InvalidTarget 且不将其解释为任何隐式目标

#### Scenario: frame 后 live 对象失效
- **WHEN** frame 中目标有效但提交前 live 对象表已不存在该 `ObjectId`
- **THEN** 最终验证失败且本次提交不调用游戏动作 API

### Requirement: 提交前准入只否决、不重选
宿主 SHALL 在锁定目标之后、提交之前按目标选择法则否决敌对意图：被否决时 SHALL 返回 `TargetUnavailable`，且 SHALL NOT 重新解析、替换实体或改成"退而求其次打另一个"。准入 SHALL 只作用于敌对意图；目录声明为非敌对的动作 SHALL NOT 被该规则拦截。

#### Scenario: 目标不在敌对列表
- **WHEN** 一个敌对意图锁定了一个不在本帧敌对列表、也不是当前选中目标的 `ObjectId`
- **THEN** 冻结失败并返回 `TargetUnavailable`，调度器不会尝试其他目标

#### Scenario: 治疗动作
- **WHEN** 一个目录声明为友方的动作指向队友
- **THEN** 准入规则不介入，动作照常进入射程与视线校验

### Requirement: 目标解析使用统一动作错误码
目标解析 SHALL 是动作执行流程的一步。失败 SHALL 返回 `ActionExecutionResult.Error(ErrorCode)`；`ErrorCode` SHALL 是封闭、稳定、与显示文本解耦的错误码枚举，至少覆盖 `TargetMissing`、`TargetUnavailable`、`SourceUnavailable` 和 `InvalidTarget`。公共结果 SHALL 只携带成功标志、该枚举值与尝试 id，SHALL NOT 包含任意动态错误字符串；宿主 MAY 根据 code 本地化显示文本。系统 SHALL NOT 定义独立的目标失败模型。

#### Scenario: 所需分区不可用
- **WHEN** 解析依赖的 frame 分区整体不可用
- **THEN** 返回 `ActionExecutionResult.Error(ErrorCode.SourceUnavailable)`，不改写记忆且不选择替代目标

### Requirement: 几何规则明确
公共几何 SHALL 使用 X/Z 水平面、Y 高度和 yalms；朝向 SHALL 归一化到 `[-pi, pi)`。对 circle、fan、rectangle、line 与以目标为中心的 splash，其 membership SHALL 计入实体的 hitbox 半径，并把恰好相切的边界也算作在内。NaN、Infinity、负尺寸、非法角度或缺失位置 SHALL 返回 `GeometryInvalid`，SHALL NOT clamp 或猜测。AoE 计数 SHALL 按稳定的 `ObjectId` 顺序求值一套冻结的帧实体集合，且它自身 SHALL NOT 选择或提交目标。

#### Scenario: 实体恰在边界
- **WHEN** 实体 hitbox 与形状边界相切
- **THEN** membership 为 true

#### Scenario: 诗人统计一团 AoE
- **WHEN** 当前帧里有三个敌对 hitbox 与一个以目标为中心的 splash 相交
- **THEN** 几何确定性地报出三个成员，而执行侧另外保留一个单独锁定的动作目标

### Requirement: 动作种类经同一个可执行动作模型落地
系统 SHALL 用同一个可执行的动作模型表达 spell、item、potion 与 virtual 动作：动作 SHALL 经 `ActionCatalogKey` 引用、由 `ActionKind` 标定、按 `ActionLane` 派发，且不在调用点重新引入只属于 spell 的命名。

#### Scenario: 爆发药动作执行
- **WHEN** 一个携带 `ActionKind.Potion` 的动作被执行
- **THEN** MemApi 走物品执行的语义，也不做只属于 spell 的解锁或等级检查
