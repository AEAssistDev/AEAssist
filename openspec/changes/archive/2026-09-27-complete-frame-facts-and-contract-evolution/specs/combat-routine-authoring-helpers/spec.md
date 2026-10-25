## ADDED Requirements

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
