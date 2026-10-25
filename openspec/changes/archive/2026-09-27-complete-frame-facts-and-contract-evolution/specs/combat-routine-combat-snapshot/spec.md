## MODIFIED Requirements

### Requirement: 公共 DTO、单位和缺失语义明确
公共 schema SHALL 以只读纯值 DTO 定义 header、player、current target、entity、enemy、party、source-aware status、versioned job gauge、action state、encounter、event、bounded submitted/confirmed execution history 与 target memory。player/entity SHALL 包含可获得的运行时身份、job/level、有限位置/朝向/hitbox、HP/MP、cast（含**读条剩余毫秒**，用于打断窗口判断）、combat/death/targetability 与训练假人事实；encounter SHALL 明确提供 combat、countdown milliseconds、territory、duty、weather 和各自 availability。每个 collection partition 和 event/history batch SHALL 使用 host profile 的非零固定 capacity；event batch 超量时 SHALL 保留已收到的事件、在其 `EventLoss` 里报告 `EventLossKind` 的 `Partial` 取值并附原因标识（如 `"CapacityExceeded"`），collection partition 超量时宿主 SHALL 跳过整帧、SHALL NOT 发布被截断的分区。`Partial` 是 `EventLossKind` 的取值，SHALL NOT 被当作 `Availability` 的取值。action state SHALL 只为 candidate prepare 时 catalog 声明且去重的 action IDs 建表，声明数超过 profile capacity SHALL 拒绝整目录 candidate。坐标使用有限 yalms、角度使用有限 radians、duration/countdown/cooldown 使用单调或明确时基的 `Ms`；单字段缺失使用 nullable，整个来源不可用才使用封闭 `Availability`。任何不可用事实 SHALL NOT 伪装为零、`true`、`false` 或空集合。

**角色与队友几何 SHALL 由帧给出，不由 ACR 从 job id 反推**：player 与每个 party member SHALL 带 `JobRole`（值对齐游戏 `ClassJob.Role`：1 tank / 2 melee dps / 3 ranged dps / 4 healer / 5 magic dps），party member SHALL 另带有限位置、有限朝向、hitbox 半径、读条状态（含读条剩余毫秒）与 targetability。契约 SHALL NOT 提供 job id → 角色的手写映射表：那张表是内容知识，会随新职业静默失效。**帧给数据、ACR 给策略**——"哪些角色优先照顾"是 ACR 自己的顺序判断。

**帧上的每个字段 SHALL 有可信来源**：宿主 SHALL 只发布能采样到的事实，读不到的字段 SHALL 报 null 而不是占位值。契约 SHALL 在字段上写明该事实的来源，或写明"当前来源不提供、恒 null"，使作者不必靠试来发现某个字段永远是空的。具体地，player 的 `IsMoving`、encounter 的战斗已持续毫秒/等级同步/同步后等级、action state 的 recast group、execution history 的目标位置 SHALL 按各自来源填上；逐实体的移动与自身战斗状态在游戏侧没有可信读法，SHALL 保持 null 并在注释中声明这一点。战斗已持续毫秒 SHALL 由宿主按"进入战斗"的上升沿记账，使依赖它的 plan 激活策略与 timeline condition 在生产来源下可用。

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

#### Scenario: 队友的角色与几何不需要 ACR 自己查表
- **WHEN** 一条规则要挑"最该保护的队友"，条件是角色次序加血量比例，并要判断该队友是否在某个范围形状内
- **THEN** 它从 party member 快照上直接读到角色、位置、hitbox 半径与读条事实，不需要拿 `ObjectId` 回实体表反查、也不需要为角色维护手写职业表；"哪个角色优先"仍由 ACR 自己决定

#### Scenario: 没有来源的事实不伪装
- **WHEN** 作者读一个当前来源不提供的事实（如某个实体的自身战斗状态）
- **THEN** 该字段为 null，且契约在该字段上写明"来源不提供"，作者不会写出一个永远进不去的分支

#### Scenario: 战斗已持续毫秒可用于起手判断
- **WHEN** 玩家进入战斗且过了若干帧
- **THEN** encounter 战斗已持续毫秒给出从进入战斗起算的单调毫秒值，依赖它的 plan 激活策略与 timeline condition 能真正命中；不在战斗中时为 null

#### Scenario: 等级同步按副本同步等级推导
- **WHEN** 玩家在当前副本内且等级高于该副本的同步等级
- **THEN** encounter 报"已同步"并给出同步后等级；不在副本内或读不到同步信息时报 null，不得猜
