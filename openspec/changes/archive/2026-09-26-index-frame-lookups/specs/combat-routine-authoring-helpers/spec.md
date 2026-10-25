## MODIFIED Requirements

### Requirement: Frame lookups use host-provided helpers
Contracts SHALL provide `FrameQuery.Action(in CombatFrame, ActionCatalogKey)` returning the matching `ActionStateSnapshot?` and `FrameQuery.Status(in CombatFrame, ulong targetObjectId, uint statusId)` returning the matching `StatusSnapshot?`, so ACR authors do not hand-write per-frame O(n) scans. **这些 helper SHALL NOT 自己逐条扫描**：动作与状态查询 SHALL 走帧携带的查询索引，逐条扫描只作为"这一帧没有索引"时的回退（手工构造的帧、尚未装载 catalog 的帧）。索引为空是"没有索引"，SHALL NOT 被当作"查不到"。frame 参数 SHALL 是 `in TFrame` 泛型约束 `where TFrame : ICombatFrame`，使宿主握着具体 `CombatFrame` 时调用不装箱。Helpers SHALL read only the current frame partition, honour partition `Availability` (return `null` when `Unavailable`), and SHALL NOT retain the frame, span, or any borrowed reference after returning. Contracts SHALL additionally provide these combat-query helpers on `FrameQuery`: `ActionReady(in CombatFrame, ActionCatalogKey)` returning `bool` (action is available, unlocked, usable and has resolved id); `ActionReadySoon(in CombatFrame, ActionCatalogKey, long withinMs)` returning `bool` (action is unlocked and cooldown remaining is within the given window); `HasOwnedStatus(in CombatFrame, uint statusId)` returning `bool` (player self has the status owned by self); `OwnedStatusRemaining(in CombatFrame, ulong targetObjectId, params uint[] statusIds)` returning `long?` (remaining ms of the first matching player-owned status, or null); `RecentlyUsedAction(in CombatFrame, ActionCatalogKey, long windowMs)` returning `bool` (action was submitted or confirmed within the window); `HasAttackableTarget(in CombatFrame)` returning `bool`; `CountNearTarget(in CombatFrame, float radiusYalms)` returning `int`; `TryCurrentEntity(in CombatFrame, out EntitySnapshot)` returning `bool`. Authors MAY still scan partitions directly, but the Demo reference rotation SHALL use these helpers for every keyed action, status, target and history lookup. The type formerly known as `FrameFind` is renamed to `FrameQuery`; the old name SHALL NOT appear in new code.

**`OwnedStatusRemaining` SHALL 额外提供 1 个与 2 个状态 id 的零分配重载**，使"双 DoT 一族的新旧 id"这类调用不必经 `params` 分配数组；`params` 重载 SHALL 保留但只用于三个及以上 id 的非热路径。它的宿主实现 SHALL 把"施加者是自己"放进扫描条件里（先取首条再判施加者会漏掉玩家自己那条——同一对 `(目标, 状态)` 允许有多条，别人施加的可能排在前面），并在有索引时沿同键链走到底。**规格与实现不得再互相矛盾**：既要求"Demo 的每次 keyed 查询都走这些 helper"、又让 helper 每次调用分配一个数组，等于逼作者二选一。Demo SHALL NOT 为绕开这条 helper 的分配而保留私有扫描。

#### Scenario: Action state lookup on unavailable partition
- **WHEN** a resolver calls `FrameQuery.Action` while the `ActionStates` partition is `Unavailable`
- **THEN** the helper returns `null` and the resolver treats the action as not-ready rather than scanning an empty span

#### Scenario: Author removes hand-written scan
- **WHEN** the Demo resolver previously called a private `Ready(frame, "iron-jaws")` helper
- **THEN** after migration it calls `FrameQuery.ActionReady(frame, BardActions.IronJawsKey)` and the private scan helper is removed

#### Scenario: Author checks player status
- **WHEN** a resolver needs to check if the player has Hawk's Eye buff
- **THEN** it calls `FrameQuery.HasOwnedStatus(frame, BardActions.HawksEyeStatus)` instead of hand-writing a span scan

#### Scenario: 双 DoT 刷新窗口的判断不分配
- **WHEN** 一条规则用两个状态 id 调 `OwnedStatusRemaining`（如 Caustic Bite 与 Venomous Bite 一族）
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
