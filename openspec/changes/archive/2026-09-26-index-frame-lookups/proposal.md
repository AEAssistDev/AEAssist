## Why

`FrameQuery.Action` 与 `FrameQuery.Status` 是**每帧几十次**的调用点，实现却是逐条线扫。`combat-routine-authoring-helpers` 当初立这两条 helper 的理由写的正是"eliminate the per-frame O(n) scans that ACR authors would otherwise hand-write"——它消除了**作者手写**扫描，自己却留了一份扫描。作者侧那 31 个调用点（Demo 的规模）每次都在付这份钱。

两边的量级不一样：

- **动作表**：表长恰好等于 ACR 声明的 catalog 条目数（sampler 一条不多一条不少地填满）。Demo 是 37 条。
- **状态表**：这是一张**跨所有战斗对象**拍平的 `(挂载者 ObjectId, StatusId)` 表，容量 512。真实采样遍历整个 objectTable、对每个 `IBattleChara` 展开整条 `StatusList`（`Framework/MemApi/MemApiCombatFrameSnapshotSource.cs:107-124`），8 人副本带小怪时几百条很正常。查目标身上一个 debuff 可能要扫到底。

同一个 helper 还有两处独立的毛病：

- `OwnedStatusRemaining` 的 `params uint[]` **每次调用都分配一个数组**。Demo 作者已经撞上了——`BardBurst.cs` 曾为此手写私有扫描绕开它，而 `combat-routine-authoring-helpers` 明写"Demo SHALL use these helpers for every keyed lookup"。**规格与实现互相矛盾了**：照规格写就每帧分配，照性能写就违反规格。
- 该 helper 先取首条匹配再检查施加者。同一对 `(目标, 状态)` 允许有多条（施加者不同），别人施加的那条排在前面时，**玩家自己那条会被漏判成"我没有这个 buff"**。

## What Changes

### 帧携带两张查询索引

`CombatFrame` 于末尾追加两个带默认值的字段（ABI 9 → 10）：

- `ActionStateIndex`：catalog key → 槽位。内容只跟声明有关，在 `ConfigureActions` 里建一次随 generation 复用，每帧零成本。
- `StatusIndex`：`(挂载者, StatusId)` → 槽位，外加一条"同键链"（`NextOfSameKey`）让同键的每一条都能被枚举到。状态内容每帧变，索引每帧就地重建。

哈希与探测规则**只写在契约类型内部**（`Contracts/CombatFrame/FrameIndex.cs`），宿主只调 `Build`——同一个约定写第二遍就会写歪一次。桶表存"槽位 + 1"、0 表示空桶；探测循环有显式上界，病态表也必然终止；装载因子 ≤ 0.5 由"容量超限整帧跳过"结构性保证。

`StatusIndex` 维护同键链而不是只留首个匹配，是因为 `FrameQuery.Status` 承诺"取槽位最小的那条"（等价于线扫的首个匹配），而 timeline 的 `sourceStatus` 条件还要按施加者/剩余时长过滤，必须能走完同键的每一条。

### 索引为空时回退线扫

`default(CombatFrame)` 与测试里那些 `with { ... }` 手工构造的帧没有索引。**"没有索引"不是"查不到"**——必须回退线扫，否则手工造帧的测试与任何还没装载 catalog 的帧会全线误报"动作不可用"。

### 顺序不变量升格为契约，并加一道核对

`CombatFramePublisher.ConfigureActions` 本来就 `OrderBy(Key.Value, Ordinal)`，所以已发布帧的动作表必然按 key 有序。这条以前只是实现细节（有它没它查询都能中，因为是线扫）；现在索引建立在它之上，**错了会静默查不中**。所以：排序后的顺序即槽位顺序、即来源必须照抄的回填顺序，这条写进规格；换代后第一帧核对一次（`MatchesDeclaration`，O(n) 一次而非每帧），不符就按采样故障整帧跳过。

### `FrameQuery` 改成泛型 + `in`，消除装箱

宿主内部手里握的是具体的 `CombatFrame` 结构体，而 helper 收 `ICombatFrame`——每次调用按值装箱一整个帧（八百多字节）。`TimelineRuntime` 每帧按 trigger 求值，这一处就能把"零分配扫描"变成"每帧几十 KB"。方法全部改成 `in TFrame` 泛型（`where TFrame : ICombatFrame`），约束调用不装箱，作者侧调用点一个字都不用改。加泛型不是 ABI 破坏，版本号只因为帧布局而升。

### `OwnedStatusRemaining` 修两处

- 加 1-id 与 2-id 的**零分配重载**（`GcdDotRules.cs` 那两条双 DoT 调用自动绑到新重载）。原 `params` 重载保留，只在三个及以上 id 时使用。
- **施加者条件放进扫描里**，并在索引下沿同键链走到底。`BardBurst.cs` 的私有扫描随之删除，规格与实现重新一致。

### 宿主消费点也走索引

`AttemptLedger.ConfirmItems`（原来是 attempts × actionStates 双层扫描）、`CombatRoutineService.Freeze`、`TimelineRuntime` 的 `ActionFact` / `StatusFact` 全部改用 helper 或索引。`StatusFact` 走 `First` + `Next` 链而非只取首条。

### 行为不变的部分

作者 API 签名与返回语义全部不变（只加不删）。`FrameQuery.Status` 的"取首个匹配"语义、动作表的排序去重、容量与溢出策略、`AttemptLedger` 的确认判据、timeline 的 condition 求值结果——都不变。索引是纯性能手段，判据是"与线扫逐对等价"，有差分测试按这条守。
