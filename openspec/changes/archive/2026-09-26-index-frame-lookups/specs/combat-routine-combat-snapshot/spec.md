## MODIFIED Requirements

### Requirement: 稳定容量后的正常 Update 为零托管分配
预热和容量稳定后，正常 Update 的 frame 发布与读取 SHALL 产生 `0 B/update` 托管 GC allocation。严格只读语义 SHALL 通过 callback 生命周期及宿主固定容量存储保证，不得为此引入公共关联标识、lease、version 或运行时过期检查。

**按 key 的帧查询也在这条之内**：`FrameQuery` 的 frame 参数 SHALL 是 `in TFrame` 泛型（`where TFrame : ICombatFrame`），使调用方握着具体 `CombatFrame` 结构体时不发生按值装箱——把整个帧装箱（八百多字节）再调用，会让几十次查询变成每帧几十 KB，与"零分配"直接冲突。作者侧传接口变量 SHALL 照常工作。

**回调边界同样在这条之内**：宿主 SHALL NOT 每派发一个 package 回调就把 `CombatFrame` 结构体转成 `ICombatFrame`（那是一次整帧装箱，resolver 每帧几十次就是几十 KB）。宿主 SHALL 持有可复用的 `ICombatFrame` 视图并在每帧就地改写它，所有包侧回调共用同一个实例。借出的实例 SHALL 只在当前 callback 内有效；作者越界保留它读到的是新一帧的数据——与持有一个装箱帧读到旧数据一样，都不属于可依赖的行为。宿主 SHALL NOT 在稳态帧里每次调用都新建委托（方法组转换会分配）：交给账本、事件批等处的回调 SHALL 缓存成字段。

#### Scenario: 稳态 allocation profile
- **WHEN** benchmark 在预热和容量稳定后测量正常 Update 的发布与读取
- **THEN** 每次 Update 的托管 GC allocation 为 `0 B`

#### Scenario: 逐 key 查询不分配
- **WHEN** benchmark 对已发布的帧逐条查询动作表（catalog 规模）与状态表（跨越多个战斗对象、每帧数十次查询，含沿同键链走到底的自身状态查询）
- **THEN** 查询侧每次 Update 的托管 GC allocation 为 `0 B`，且不随表长增长

#### Scenario: 宿主握着具体帧查询
- **WHEN** 宿主内部（timeline 条件求值、attempt 结算、提交前冻结）用具体的 `CombatFrame` 调 `FrameQuery`
- **THEN** 不产生装箱分配；与作者经 `ICombatFrame` 调用得到同一结果

#### Scenario: 一个有几十条 resolver 的 rotation 跑稳态帧
- **WHEN** benchmark 跑完整 resolver 链且全部返回 NoDecision
- **THEN** 该 profile 的托管分配与什么都不做的 idle profile 相同（都是 0），差值不随 resolver 数量增长

#### Scenario: 回调看到的帧与宿主算的一致
- **WHEN** 宿主在一帧内依次派发 lifecycle、resolver 链、plan 步进与执行事件回调
- **THEN** 每个回调读到的都是本帧的同一份数据（窗口与两份历史含在内），与直接把该帧结构体交给它一样

### Requirement: 公共 DTO、单位和缺失语义明确
公共 schema SHALL 以只读纯值 DTO 定义 header、player、current target、entity、enemy、party、source-aware status、versioned job gauge、action state、encounter、event、bounded submitted/confirmed execution history 与 target memory。player/entity SHALL 包含可获得的运行时身份、job/level、有限位置/朝向/hitbox、HP/MP、cast（含**读条剩余毫秒**，用于打断窗口判断）、combat/death/targetability 与训练假人事实；encounter SHALL 明确提供 combat、countdown milliseconds、territory、duty、weather 和各自 availability。每个 collection partition 和 event/history batch SHALL 使用 host profile 的非零固定 capacity；event batch 超量时 SHALL 保留已收到的事件、在其 `EventLoss` 里报告 `EventLossKind` 的 `Partial` 取值并附原因标识（如 `"CapacityExceeded"`），collection partition 超量时宿主 SHALL 跳过整帧、SHALL NOT 发布被截断的分区。`Partial` 是 `EventLossKind` 的取值，SHALL NOT 被当作 `Availability` 的取值。action state SHALL 只为 candidate prepare 时 catalog 声明且去重的 action IDs 建表，声明数超过 profile capacity SHALL 拒绝整目录 candidate。坐标使用有限 yalms、角度使用有限 radians、duration/countdown/cooldown 使用单调或明确时基的 `Ms`；单字段缺失使用 nullable，整个来源不可用才使用封闭 `Availability`。任何不可用事实 SHALL NOT 伪装为零、`true`、`false` 或空集合。

frame SHALL 另外携带两张 keyed 查询索引：动作表按 catalog key、状态表按 `(挂载者 ObjectId, StatusId)`。索引 SHALL 是自包含的帧内数据，SHALL NOT 携带公共关联标识、lease 或 version，SHALL NOT 让调用方改写集合内容。**索引为空 SHALL 表示"这一帧没有索引"，调用方 SHALL 回退逐条扫描，SHALL NOT 把它当成"查不到"**——所以手工构造的帧与尚未装载 catalog 的帧行为不变。状态表的同一对 `(挂载者, StatusId)` 允许出现多条（施加者不同），索引 SHALL 使这些条目全部可达，且取"槽位最小"的那条与逐条扫描取首个匹配等价。已发布帧的动作表 SHALL 按 catalog key 的 ordinal 序有序且 key 唯一，这条 SHALL 同时是 sampler 回填槽位的顺序；宿主 SHALL 在换代后的第一帧核对一次，不符时按采样故障整帧跳过而不是发布一张索引与表对不上的帧。

#### Scenario: 动作不可用的原因可区分
- **WHEN** 作者需要判断"等一拍再放"还是"换个动作"
- **THEN** action state 除复合的可用性外，还给出冷却是否转好（含滑步窗口）与资源是否够两个独立事实，且作者可经 `FrameQuery.ActionBlockedBy` 得到首要原因，不需要自己反推

#### Scenario: 多充能动作的冷却是"还要多久能用"而不是"攒满所有层"
- **WHEN** 一个两层充能的动作刚用掉一层
- **THEN** `CooldownRemainingMs` 为 0（现在就能按），`NextChargeRemainingMs` 报的是再攒一层的时间，`CooldownDurationMs` 报的是**单层**复唱时长；三者不得都退回同一个"组总时长减已过时间"的值

#### Scenario: 没在读条
- **WHEN** 玩家或实体当前不在读条
- **THEN** 读条剩余报 null（没有这件事），而不是 0（会被读成"读条刚好走到头"）

#### Scenario: 职业 gauge 来源不可用
- **WHEN** 宿主无法读取当前职业 gauge
- **THEN** gauge 分区报告 unavailable 且无 payload，其他已采样分区仍正常发布

#### Scenario: 动作状态可用于决策
- **WHEN** resolver 判断一个动作当前是否可提交
- **THEN** 当前 frame 提供该目录动作的 resolved identity、冷却、充能、解锁、可用性和执行相关事实，而无需 package 查询宿主服务

#### Scenario: Current target is absent
- **WHEN** the source is readable and the player has no current target
- **THEN** current-target availability is available with no target identity, distinct from an unavailable target source

#### Scenario: Encounter source is unavailable
- **WHEN** duty or countdown facts cannot be sampled
- **THEN** those facts report unavailable and are not represented as duty ID zero or countdown zero

#### Scenario: 声明动作超过容量
- **WHEN** package 去重后的 action-state action IDs 超过 profile capacity
- **THEN** 整个 package-directory candidate 准备失败且 production snapshot 不变

#### Scenario: 逐条扫描与索引给出同一答案
- **WHEN** 同一批动作/状态数据分别放进一张带索引的帧与一张不带索引的帧，逐 key 逐对比较两条路径
- **THEN** 每对查询的命中与返回值完全一致，包括未命中、同键多条时的首条选择、以及"玩家施加的那条排在别人之后"的情形

#### Scenario: 索引与集合来自不同帧
- **WHEN** 调用方把 A 帧的索引配 B 帧的集合来查询
- **THEN** 查询按"查不中"处理，不返回另一帧里那条动作的数据、不抛越界

#### Scenario: 来源没有按声明顺序回填
- **WHEN** sampler 返回的条目顺序与冻结的声明顺序不一致
- **THEN** 宿主在换代后的第一帧核对出来并整帧跳过、计入采样故障，而不是发布一张查询会静默落空的帧

### Requirement: 采样防止撕裂
每个可变来源 SHALL 使用原子批量读取、generation 校验或有界重试。重试耗尽 SHALL 使该整体分区不可用，SHALL NOT 发布混合 generation。

查询索引 SHALL 随它描述的集合同生同死：动作索引与冻结的采样配置 SHALL 作为一个整体发布（分两次读会读到"表换了、索引还是旧的"）；动作索引的表 SHALL 在每次换代时新分配，SHALL NOT 原地重建——宿主会跨帧持有旧帧，原地重建会让旧帧的索引指向新表。状态索引 SHALL 与状态集合同缓冲，在同一帧内一起被覆盖。

#### Scenario: 复制期间来源变化
- **WHEN** generation 在复制前后不同且重试耗尽
- **THEN** 对应分区不可用且不含混合值

#### Scenario: 跨帧持有旧帧
- **WHEN** 宿主留着一帧、期间宿主又发布了若干帧
- **THEN** 用旧帧的索引查旧帧的集合仍得到该帧当时的结果
