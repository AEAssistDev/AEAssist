## MODIFIED Requirements

### Requirement: ActionTarget 只支持封闭显式变体
公共 `ActionTarget` SHALL 只包含 `Self`、`CurrentTarget`、`LastSelectedHostile`、`LastSelectedPartyMember`、`LastSelectedFriendly`、`PartySlot`、`ObjectId` 和 `Location`。`CurrentTarget` SHALL resolve only from the callback's current `CombatFrame`; an explicitly designated entity SHALL use `ObjectId`. It SHALL NOT include target's target, auto-target, fallback, predicate, callback, or host object.

`PartySlot` 的槽位编号 SHALL 是 **1-based（1..8）**，与帧内 `PartyMemberSnapshot.Slot`、小队列表的槽位口径以及"单人时以玩家自身作为 1 号成员兜底"的既有行为一致；`0` SHALL NOT 表示任何槽位。契约在 `PartySlot`、`ActionTarget.ForPartySlot` 与 `PartyMemberSnapshot.Slot` 上的文档 SHALL 一致地写明这条，使作者按文档传值即可命中。

#### Scenario: 检查目标模型
- **WHEN** contract test 反射目标变体
- **THEN** 只存在规定的显式变体

#### Scenario: Resolve current target
- **WHEN** a Bard intent uses `CurrentTarget` and the frame contains a nonzero current-target `ObjectId`
- **THEN** resolution freezes that exact `ObjectId` before scheduling or submission

#### Scenario: Current-target source is unavailable
- **WHEN** a Bard intent uses `CurrentTarget` but the frame target partition is unavailable
- **THEN** resolution returns `SourceUnavailable` and does not query live host targeting

#### Scenario: 槽位编号从 1 数起
- **WHEN** 一个 intent 用 `ForPartySlot(1)`，而帧内 1 号槽位上有队友
- **THEN** 解析命中该队友；换成 `ForPartySlot(0)` 时解析报 `TargetMissing`，不会静默落到任何成员上
