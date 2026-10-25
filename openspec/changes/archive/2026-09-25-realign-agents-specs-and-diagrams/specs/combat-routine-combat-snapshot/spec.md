## MODIFIED Requirements

### Requirement: 公共 DTO、单位和缺失语义明确
公共 schema SHALL 以只读纯值 DTO 定义 header、player、current target、entity、enemy、party、source-aware status、versioned job gauge、action state、encounter、event、bounded submitted/confirmed execution history 与 target memory。player/entity SHALL 包含可获得的运行时身份、job/level、有限位置/朝向/hitbox、HP/MP、cast（含**读条剩余毫秒**，用于打断窗口判断）、combat/death/targetability 与训练假人事实；encounter SHALL 明确提供 combat、countdown milliseconds、territory、duty、weather 和各自 availability。每个 collection partition 和 event/history batch SHALL 使用 host profile 的非零固定 capacity；event batch 超量时 SHALL 保留已收到的事件、在其 `EventLoss` 里报告 `EventLossKind` 的 `Partial` 取值并附原因标识（如 `"CapacityExceeded"`），collection partition 超量时宿主 SHALL 跳过整帧、SHALL NOT 发布被截断的分区。`Partial` 是 `EventLossKind` 的取值，SHALL NOT 被当作 `Availability` 的取值。action state SHALL 只为 candidate prepare 时 catalog 声明且去重的 action IDs 建表，声明数超过 profile capacity SHALL 拒绝整目录 candidate。坐标使用有限 yalms、角度使用有限 radians、duration/countdown/cooldown 使用单调或明确时基的 `Ms`；单字段缺失使用 nullable，整个来源不可用才使用封闭 `Availability`。任何不可用事实 SHALL NOT 伪装为零、`true`、`false` 或空集合。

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
