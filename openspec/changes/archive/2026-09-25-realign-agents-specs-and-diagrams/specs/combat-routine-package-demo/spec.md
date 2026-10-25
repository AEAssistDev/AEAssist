## MODIFIED Requirements

### Requirement: Demo 是可读的作者示例
Demo SHALL 只发布一个 Standard rotation，稳定 identity 为 package `AEAssist.ACR.Demo`、rotation `demo.bard`，并通过 v5 `Rotation.Create()` delegate-first builder 组合。Toggle `use_burst=true`、Bard player、可用 gauge、非零 hostile target 与声明 action 可提交时 resolver SHALL 输出该具名 Bard action；否则输出 `ResolverResult.NoDecision`。Demo SHALL 声明至少一个 named command，声明时不指定 key（诊断名由宿主从 handler 自动派生，用 lambda 声明时退化为序号式诊断名）；宿主调用该 command 时 SHALL 复位 Demo 自身持有的状态标量，复位结果可从 Demo 自有状态观察到。execution-event callback SHALL 仅保存同一 attempt 的 Submitted 和 terminal identity/state 标量。所有动作 key SHALL 以 `static readonly ActionCatalogKey` 常量声明并被跨文件引用；歌曲短名映射 SHALL 收敛到单一静态 helper 而非在多处重复。Demo SHALL NOT 声明任何爆料药物品 id：爆发药只声明一个 catalog key，物品 id 由宿主按玩家职业与用户设置解析。Demo 的 AoE 收益判定 SHALL 按技能各自的真实形状进行，形状常量与形状工厂 SHALL 集中在一处并注明来源与版本复核条件，SHALL NOT 让同一职业的多个 AoE 技能共用一组参数。Demo SHALL NOT 包含未声明 handler 的 command、字符串哨兵 step action、`"custom."` 前缀解析或裸整数热键 VK 码。从未被 resolver 或 plan 引用的 catalog 项 SHALL 被删除或在源码注释中给出保留理由。每个 resolver 决策方法、状态转换与约定 SHALL 附带简短简体中文注释。

#### Scenario: Standard 作者值改变决策
- **WHEN** 测试修改 Demo Toggle 并推进到下一 frame
- **THEN** resolver 从新 authoring publication 读取值并产生可观察的不同决策

#### Scenario: Plan 收到动作结果
- **WHEN** Demo Plan 提交动作并收到匹配确认事件
- **THEN** Demo 观察同一 attempt 的 Submitted 与 Confirmed，Plan 随后推进

#### Scenario: Author renames a catalog key
- **WHEN** an author renames the `static readonly ActionCatalogKey IronJawsKey` field
- **THEN** every resolver, plan, request, and timeline reference updates via the constant, and no bare `"iron-jaws"` literal stands in for the catalog key outside the constant's own declaration

#### Scenario: 作者侧看不到爆发药物品 id
- **WHEN** 检查 Demo 的 catalog 与全部 resolver/plan/request 源码
- **THEN** 唯一与爆发药相关的声明是一个 `CanonicalId == 0` 的 Potion 条目与其 key，没有任何 Gemdraught 物品 id

#### Scenario: 起手序列里的药水步不携带物品
- **WHEN** Demo 的起手 plan 排入一步吃药
- **THEN** 该 step 引用作者自己的 potion key，实际物品在提交时由宿主解析

#### Scenario: 同职业不同 AoE 技能各按自己的形状判定
- **WHEN** 把敌人全部放在玩家背后、但聚在目标周围
- **THEN** Demo 的"目标中心圆"技能（如 Shadowbite）判成 AoE，"玩家面前锥形"技能（如 Ladonsbite）退回单体

### Requirement: Demo production code is concise elegant and readable
Demo SHALL organize production Bard behavior into cohesive domain-oriented files. Ordered combat decisions SHALL use table-driven resolvers where that makes priority explicit. The implementation SHALL minimize types and layers, share pure helpers for repeated combat predicates (via `FrameQuery`/`IntentBuild` from Contracts), use intent-revealing names, avoid a one-class-per-action mechanical port, and introduce no speculative generic abstraction. **"Speculative" 指的是只有一个消费者、抽出来反而要跨文件才看得懂的层**；`Kit/` 里那些"换职业逐字照抄"的声明机器不在此列（见 "Demo 区分通用声明机器与职业业务"）。Comments SHALL be sparse and explain only non-obvious combat policy, while the rotation entry SHALL remain a straightforward fluent composition.

Demo resolver methods SHALL NOT contain single-line ternary chains longer than one level of nesting or single-line `if` conditions with more than three predicates. Complex boolean decisions SHALL use early-return with named local variables or named helper methods. Demo SHALL NOT declare private helpers that duplicate Contracts-provided `FrameQuery` or `IntentBuild` methods; all action-readiness, status-presence, recent-use, target-presence and intent-construction calls SHALL use the shared helpers.

Demo 的规则 SHALL 按战斗域成组组织：一条优先级规则连同它的判据与它产生的动作 SHALL 能在同一处读完，改动一条规则 SHALL 只落在一处；resolver SHALL 分布在多个源码文件里，而不是堆进单一聚合文件，单个源码文件 SHALL 不超过 500 行。本规格 SHALL NOT 指定具体的文件名与切分方式。判据是这个 demo 必须能被一个新 ACR 作者按域定位、把用得上的一段整体照抄。

#### Scenario: Reviewer traces a Bard decision
- **WHEN** a reviewer traces why a song, DoT refresh, spender, utility, or filler wins
- **THEN** the relevant domain file, ordered resolver declaration, named predicate, and policy comment reveal the decision without traversing mechanical action classes or unrelated abstraction layers

#### Scenario: Author changes a Bard rule
- **WHEN** an author adds or changes one priority rule or repeated combat predicate
- **THEN** the edit is localized to the owning domain resolver table and, when shared, one pure helper plus focused tests

#### Scenario: Resolver uses shared helpers
- **WHEN** a resolver checks if Iron Jaws is ready
- **THEN** it calls `FrameQuery.ActionReady(frame, BardActions.IronJawsKey)` instead of a private `Ready()` helper

#### Scenario: No private duplicate helpers
- **WHEN** a reviewer searches Demo source for private helper methods
- **THEN** there are no private `Ready()`, `HasSelfStatus()`, `OwnedStatus()`, `RecentlyActive()`, `Gcd()`, `Ogcd()` or similar helpers that duplicate Contracts-provided `FrameQuery` or `IntentBuild` methods

#### Scenario: No mega ternary chains
- **WHEN** a reviewer inspects any Demo resolver method
- **THEN** no single expression contains nested ternary operators (`? :`) more than one level deep, and no single `if` condition spans more than three predicates on one line

#### Scenario: Resolver files split by domain
- **WHEN** a reviewer opens the Demo Bard directory
- **THEN** resolvers are organized into multiple files grouped by combat domain rather than a single monolithic `BardResolvers.cs`

#### Scenario: File size within limit
- **WHEN** a reviewer checks any Demo `.cs` file (excluding config/schema files)
- **THEN** no file exceeds 500 lines

### Requirement: Demo Timeline 与通用循环逻辑分离
Demo SHALL NOT 在 timeline 中声明通用循环行为（如"Soul Voice≥80 → 开爆发"、"无歌 → 恢复 sequence"），因为这些属于 resolver/lifecycle 层的通用决策逻辑。Demo 的 `Timelines/default/demo.bard.json` SHALL 只保留 boss-neutral 的 encounter 级 trigger（如倒计时触发 opener、encounter 状态联动）或为空。通用循环联动逻辑 SHALL 移入 resolver 的 setting 读取路径或 lifecycle callback。

#### Scenario: Soul Voice 联动不再由 timeline 驱动
- **WHEN** reviewer 检查 `Timelines/default/demo.bard.json`
- **THEN** 不存在由 `TimelineBardGaugeCondition(SoulVoice, ...)` 去触发 `SettingMutationAction` 改 `burst.on` 这类通用循环 trigger（倒计时 opener 里的 encounter 级设置不在此列）；burst 开关由 resolver 根据 settings 直接读取

### Requirement: Demo 提供外部 Timeline 示例
Demo SHALL 在 `Timelines/default/<RotationId>.json` 提供至少一个外部 timeline 示例文件——Demo 声明的 RotationId 是 `demo.bard`，故实际文件名是 `Timelines/default/demo.bard.json`。示例 SHALL 展示 boss-neutral 的倒计时 opener 触发与 encounter 进入时的 QT 批量设置，且 SHALL 通过宿主加载管线的词表交叉校验。

文件名 SHALL 与声明 `RotationId` 逐字相等：宿主用 `rotationId + ".json"` 拼路径去两个候选位置找文件，不一致时结果是 `NotFound`——**不报错、不告警**，示例只是静默地永不生效。所以"文件存在"本身不足以证明可用，名字也得对。

#### Scenario: 外部 timeline 示例可加载
- **WHEN** 宿主加载 `Timelines/default/demo.bard.json`
- **THEN** 所有 trigger action 引用命中 Demo Rotation 声明的 mutation/plan/command/hotkey，加载成功并 publish 到 TimelineRuntime

#### Scenario: 文件名与 RotationId 一致
- **WHEN** reviewer 比对 Demo 声明的 `RotationId` 与 `Timelines/` 下实际的文件名
- **THEN** 两者逐字相等，加载器返回的不是 `NotFound`

### Requirement: Demo demonstrates fluent composition
Demo SHALL use one ordinary package-owned Bard state object and return a Contracts `Rotation` composed from required ordered resolvers plus optional action catalog, typed UI（hotkey 声明随 UI 定义一并给出）, dynamic Plans and bindings, commands, lifecycle 与 execution-event capabilities。外部 timeline SHALL 由 `Timelines/*.json` 提供，SHALL NOT 作为 rotation 组合链的一环。The state object SHALL NOT implement a host capability interface, expose a global singleton, own an action queue, or retain `ICombatFrame` collections after callback return.

#### Scenario: Demo source is extensible
- **WHEN** an author inspects the Demo rotation entry
- **THEN** each optional capability is visible as one fluent chain operation and absent capabilities require no methods
