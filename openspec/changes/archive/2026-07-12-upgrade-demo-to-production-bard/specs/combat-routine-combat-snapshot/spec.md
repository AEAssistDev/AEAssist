# combat-routine-combat-snapshot Delta Specification

## MODIFIED Requirements

### Requirement: 公共 DTO、单位和缺失语义明确
公共 schema SHALL 以只读纯值 DTO 定义 header、player、current target、entity、enemy、party、source-aware status、versioned job gauge、action state、encounter、event、bounded submitted/confirmed execution history 与 target memory。player/entity SHALL 包含可获得的运行时身份、job/level、有限位置/朝向/hitbox、HP/MP、cast、combat/death/targetability facts；encounter SHALL 明确提供 combat、countdown milliseconds、territory、duty、weather 和各自 availability。每个 collection partition 和 event/history batch SHALL 使用 host profile 的非零固定 capacity；超量时按定义稳定保留策略增加 overflow counter 并报告 `Partial`。action state SHALL 只为 candidate prepare 时 catalog 声明且去重的 action IDs 建表，声明数超过 profile capacity SHALL 拒绝整目录 candidate。坐标使用有限 yalms、角度使用有限 radians、duration/countdown/cooldown 使用单调或明确时基的 `Ms`；单字段缺失使用 nullable，整个来源不可用才使用封闭 `Availability`。任何不可用事实 SHALL NOT 伪装为零、`true`、`false` 或空集合。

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

### Requirement: 每帧只有一个 CombatEventBatch
每帧 SHALL 内嵌唯一 `CombatEventBatch { WindowStartMs, WindowEndMs, Loss, Events }`，并 SHALL 提供从该 batch 和 host attempts 构造的同帧有界 submitted/confirmed history。窗口 SHALL 从上次 Update 的窗口终点连续覆盖至本次采样截止点；事件按 `(ObservedAtMs, SourceOrdinal, SourceSequence)` 稳定排序，除来源身份完全相同的传输副本外不得去重。batch SHALL 包含用于动作关联的请求、效果、取消、拒绝及可获得的施法或状态事件，并以完整、部分丢失或整体不可用描述来源质量。history SHALL 保留 action/item identity、actor、可用 target、attempt/request identity、submitted/confirmed time 和证据类型，不得把 submitted 推断为 confirmed。ACR、execution 与 timeline SHALL 消费同一 batch，系统 SHALL NOT 提供旁路 package 事件泵。

#### Scenario: 同一动作有多个事件来源
- **WHEN** 请求回执和效果事件在相邻 Update 间到达
- **THEN** 两者均按稳定顺序出现在同一事件批次中并可供 attempt correlation 使用

#### Scenario: Recent use needs confirmation
- **WHEN** an action was submitted but no compatible effect or confirmation event exists
- **THEN** it appears only in submitted history and confirmation-based Bard rules treat it as unconfirmed

#### Scenario: 来源报告序号缺口
- **WHEN** 一个事件来源缺失部分 sequence
- **THEN** batch 保留已收到事件并报告部分丢失，不伪造缺失事件
