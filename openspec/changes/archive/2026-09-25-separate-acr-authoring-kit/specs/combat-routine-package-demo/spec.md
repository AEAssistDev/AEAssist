## MODIFIED Requirements

### Requirement: Demo production code is concise elegant and readable
Demo SHALL organize production Bard behavior into cohesive domain-oriented files. Ordered combat decisions SHALL use table-driven resolvers where that makes priority explicit. The implementation SHALL minimize types and layers, share pure helpers for repeated combat predicates (via `FrameQuery`/`IntentBuild` from Contracts), use intent-revealing names, avoid a one-class-per-action mechanical port, and introduce no speculative generic abstraction. **"Speculative" 指的是只有一个消费者、抽出来反而要跨文件才看得懂的层**；`Kit/` 里那些"换职业逐字照抄"的声明机器不在此列（见 "Demo 区分通用声明机器与职业业务"）。Comments SHALL be sparse and explain only non-obvious combat policy, while the rotation entry SHALL remain a straightforward fluent composition.

Demo resolver methods SHALL NOT contain single-line ternary chains longer than one level of nesting or single-line `if` conditions with more than three predicates. Complex boolean decisions SHALL use early-return with named local variables or named helper methods. Demo SHALL NOT declare private helpers that duplicate Contracts-provided `FrameQuery` or `IntentBuild` methods; all action-readiness, status-presence, recent-use, target-presence and intent-construction calls SHALL use the shared helpers.

Demo resolvers SHALL be split across multiple files organized by lane or by feature domain (e.g. `GcdResolvers.cs`, `OgcdResolvers.cs`, `BardTriggerTable.cs`), not crammed into a single `BardResolvers.cs`. Each `.cs` source file in the Demo (excluding configuration/schema definition files such as `BardActions.cs` and `BardSettings.cs`) SHALL NOT exceed 500 lines.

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
- **THEN** resolvers are organized into multiple files (e.g. by lane: `GcdResolvers.cs`, `OgcdResolvers.cs`, `BardTriggerTable.cs`) rather than a single monolithic `BardResolvers.cs`

#### Scenario: File size within limit
- **WHEN** a reviewer checks any Demo `.cs` file (excluding config/schema files)
- **THEN** no file exceeds 500 lines

## ADDED Requirements

### Requirement: Demo 区分通用声明机器与职业业务
Demo 的源码 SHALL 分两层组织：`Kit/` 放与职业无关的声明机器，`Bard/` 放诗人业务。**分界是硬性的：`Kit/` 内的源码 SHALL NOT 出现任何 `Bard` 标识符引用**（注释里举例不受此限）。判据是"能不能原样搬给另一个职业用"——拿不准就留 `Bard/`，`Kit/` 只收确凿无争议的，不为了对称往里塞。

`Kit/` SHALL 容纳：Always lane 的帧级守卫、序列 → `PlanDefinition` 的构建与推进、`ActionCatalogEntry` 的构造工厂、以及控件 / named mutation / priority request 模板 / 热键四类声明 builder。`Bard/` SHALL 保留：动作与状态 id 目录、规则表读法（含爆发档位门控）、爆发窗口与保留清单、AoE 形状常量与工厂、歌曲映射、状态与生命周期回调、各 lane 规则表。

`Kit/` 的名字 SHALL NOT 用 `Authoring`：仓内 `AEAssist4.CombatRoutine.Contracts/Authoring/` 与 `AEAssist4/Modules/CombatRoutine/Authoring/` 已占用该词且含义相反（宿主给作者的表面 vs 包内私有工具），三者同名不同义。

`Kit/` 类型 SHALL 为 `internal`，命名空间 SHALL 为 `AEAssist.ACR.Demo.Kit`。

搬移 SHALL 是行为中性的：resolver 注册键与顺序、plan 步骤键编号、诊断键、catalog 内容、`RotationUi` 声明、resolver 决策结果 SHALL 全部不变，且测试源码 SHALL NOT 因此改动。

#### Scenario: 通用机器与业务分界可见
- **WHEN** 一个作者打开 Demo 源码想知道"哪部分我可以照抄给别的职业"
- **THEN** 他看 `Kit/` 目录即可，且 `Kit/` 内不出现任何 `Bard` 标识符

#### Scenario: 通用机器不引用职业符号
- **WHEN** 用 `grep -rn "Bard[A-Za-z]" src/AEAssist.ACR.Demo/Kit/` 检查
- **THEN** 零标识符级命中

#### Scenario: 带职业概念的东西不被搬进通用层
- **WHEN** 检查爆发档位（`BurstTier`/`BardBurst`）、保留清单（`BardReserve`）、规则表读法（`BardRule`）、AoE 形状常量（`BardAoeShapes`）
- **THEN** 它们全部留在 `Bard/`，`Kit/` 里没有它们的替代物或转发外壳

#### Scenario: 搬移不改行为
- **WHEN** 搬移完成后跑全量测试
- **THEN** 全部通过且测试源码没有任何改动

#### Scenario: 声明 builder 不靠位置实参重建值
- **WHEN** 检查 `Kit/UiControls` 与 `Kit/RotationHotkeys` 里挂条件后再构造契约记录的代码
- **THEN** 它使用命名实参（契约记录以后新增字段时不会静默错位），且发生在 `Build()` 时而非每次挂条件时
