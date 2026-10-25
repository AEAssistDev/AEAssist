# combat-routine-targeting Delta Specification

## MODIFIED Requirements

### Requirement: ActionTarget 只支持封闭显式变体
公共 `ActionTarget` SHALL 只包含 `Self`、`CurrentTarget`、`LastSelectedHostile`、`LastSelectedPartyMember`、`LastSelectedFriendly`、`PartySlot`、`ObjectId` 和 `Location`。`CurrentTarget` SHALL resolve only from the callback's current `CombatFrame`; an explicitly designated entity SHALL use `ObjectId`. It SHALL NOT include target's target, auto-target, fallback, predicate, callback, or host object.

#### Scenario: Resolve current target
- **WHEN** a Bard intent uses `CurrentTarget` and the frame contains a nonzero current-target `ObjectId`
- **THEN** resolution freezes that exact `ObjectId` before scheduling or submission

#### Scenario: Current-target source is unavailable
- **WHEN** a Bard intent uses `CurrentTarget` but the frame target partition is unavailable
- **THEN** resolution returns `SourceUnavailable` and does not query live host targeting

### Requirement: ResolvedActionTarget 冻结解析结果
目标解析 SHALL 只读取 callback 直接收到的当前 `CombatFrame`，并只冻结 `ObjectId` 或有限位置；`CurrentTarget` 和 `PartySlot` SHALL 冻结解析时 entity/occupant 的 `ObjectId`。`ObjectId` 值 `0` SHALL 表示缺失/非法身份，不得表示 self、current target 或自动选择。提交前 SHALL 直接以当前 live 宿主对象表最终验证同一非零 `ObjectId` 的存在、可用性、hitbox-aware geometry 和动作约束；失败 SHALL NOT 重新解析 current target/槽位、恢复为 frame 对象或选择替代目标。位置目标 SHALL 最终验证数值有限且符合动作约束。

#### Scenario: PartySlot 解析后换人
- **WHEN** 原 occupant 离开且槽位被另一实体占用
- **THEN** 原 `ObjectId` 验证失败且不指向新 occupant

#### Scenario: Current target changes after resolution
- **WHEN** the player changes target after Bard resolves `CurrentTarget` but before submission
- **THEN** final validation still evaluates the frozen original `ObjectId` and never substitutes the new target

#### Scenario: frame 后 live 对象失效
- **WHEN** frame 中目标有效但提交前 live 对象表已不存在该 `ObjectId`
- **THEN** 最终验证失败且本次提交不调用游戏动作 API

### Requirement: 几何规则明确
公共几何 SHALL 使用 X/Z 水平面、Y 高度和 yalms；朝向 SHALL 归一化到 `[-pi, pi)`。circle、fan、rectangle、line and target-centered splash membership SHALL account for entity hitbox radius and include touching boundaries. NaN、Infinity、负尺寸、非法角度或缺失位置 SHALL 返回 `GeometryInvalid`，SHALL NOT clamp 或猜测。AoE counting SHALL evaluate a frozen frame entity set in stable `ObjectId` order and SHALL NOT itself select or submit a target.

#### Scenario: 实体恰在边界
- **WHEN** 实体 hitbox 与形状边界相切
- **THEN** membership 为 true

#### Scenario: Bard counts an AoE cluster
- **WHEN** three hostile hitboxes intersect a target-centered splash in the current frame
- **THEN** geometry reports three members deterministically while execution retains one separately frozen action target
