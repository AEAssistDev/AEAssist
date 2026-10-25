## MODIFIED Requirements

### Requirement: CombatFrame 是当前 Update 的只读不可变环境快照
宿主 SHALL 在每次 Update 构建并校验完整只读 `CombatFrame`，并将同一帧值直接传给该 Update 内的 resolver、Plan、lifecycle、execution-event 与作者决策 callback。frame 及其集合仅在当前 callback 内有效且期间 SHALL NOT 变化；package 需要历史数据时 SHALL 只复制所需标量。公共 API SHALL NOT 暴露宿主对象、能力对象或可变集合，也 SHALL NOT 提供 augmenter、lease、version 或运行时过期检查。

#### Scenario: callback 读取当前 frame
- **WHEN** 宿主调用任一接收 `CombatFrame` 的 package callback
- **THEN** callback 在返回前可读取完整一致的当前帧数据，返回后不得保留 frame 或集合引用

### Requirement: 公共 DTO、单位和缺失语义明确
公共 schema SHALL 以只读纯值 DTO 定义 header、player、entity、party、status、gauge、action state、event 与 target memory。每个 collection partition 和 event batch SHALL 使用 host profile 的非零固定 capacity；超量时按 `(ObjectId, StatusId, ActionId, ObservedAtMs, SourceOrdinal, SourceSequence)` 对适用键稳定保留最早项、拒绝 newest、增加 partition overflow counter，并报告 `Partial`。action state SHALL 只为 candidate prepare 时声明且去重的 action IDs 建表，声明数超过 profile capacity SHALL 拒绝整目录 candidate，运行时不得按任意 ID 无界填充。坐标使用有限 yalms、角度使用有限 radians、时间使用单调 `Ms`；单字段缺失使用 nullable，整个来源不可用才使用封闭 `Availability`。

#### Scenario: 职业 gauge 来源不可用
- **WHEN** 宿主无法读取当前职业 gauge
- **THEN** gauge 分区报告 unavailable 且无 payload，其他已采样分区仍正常发布

#### Scenario: 动作状态可用于决策
- **WHEN** resolver 判断一个动作当前是否可提交
- **THEN** 当前 frame 提供该动作的冷却、充能、可用性和执行窗口事实，而无需 package 查询宿主服务

#### Scenario: 声明动作超过容量
- **WHEN** package 去重后的 action-state action IDs 超过 profile capacity
- **THEN** 整个 package-directory candidate 准备失败且 production snapshot 不变

### Requirement: 每帧只有一个 CombatEventBatch
每帧 SHALL 内嵌唯一 `CombatEventBatch { WindowStartMs, WindowEndMs, Loss, Events }`。窗口 SHALL 从上次 Update 的窗口终点连续覆盖至本次采样截止点；事件按 `(ObservedAtMs, SourceOrdinal, SourceSequence)` 稳定排序，除来源身份完全相同的传输副本外不得去重。batch SHALL 包含用于动作关联的请求、效果、取消、拒绝及可获得的施法或状态事件，并以完整、部分丢失或整体不可用描述来源质量。ACR、execution 与 timeline SHALL 消费同一 batch，系统 SHALL NOT 提供旁路 package 事件泵。

#### Scenario: 同一动作有多个事件来源
- **WHEN** 请求回执和效果事件在相邻 Update 间到达
- **THEN** 两者均按稳定顺序出现在同一事件批次中并可供 attempt correlation 使用

#### Scenario: 来源报告序号缺口
- **WHEN** 一个事件来源缺失部分 sequence
- **THEN** batch 保留已收到事件并报告部分丢失，不伪造缺失事件
