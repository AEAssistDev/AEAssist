# combat-routine-target-memory Specification

## Purpose


规定归宿主所有的分类目标记忆，以及它"每帧一份、发布之后不可变"的发布契约。要划定的是"记什么、什么时候作废、解析不出来时给出哪一种封闭失败"这三件事的边界。
## Requirements

### Requirement: 宿主保存分类的最后选择

生产 Update 管线 SHALL 只从 MemApi 的用户目标观测流采样目标；来源 SHALL 是游戏报告的真实用户选中迁移，宿主程序设目标、resolver 与 Plan 设目标、当前目标轮询、以及目标记忆自身，都 SHALL NOT 产生观测。一条有效观测 SHALL 更新 hostile、party member 或 friendly 中的对应一项；每项 SHALL 只含非零的 `ObjectId`、分类、观测的单调时间、territory 与运行时会话标识。选中 party member SHALL 同时更新队伍与友好两项；清空、程序设置或无法分类的观测 SHALL NOT 改写记忆。

#### Scenario: 用户选中一个队友
- **WHEN** 生产目标采样观察到用户选中了一个有效的 party member
- **THEN** 队伍与友好两项记下该 `ObjectId`，hostile 一项保持不变

#### Scenario: territory 切换
- **WHEN** territory 身份发生变化
- **THEN** 下一帧的三项目标记忆全为空，旧 `ObjectId` 解析不出来

### Requirement: 目标记忆按当前帧解析

解析 SHALL 在当前帧里校验记录的 `ObjectId`、分类、属地与队伍归属。校验失败 SHALL 返回封闭的失败码，SHALL NOT 修改记录、SHALL NOT 维护有效性或恢复的状态机、SHALL NOT 跨类别查找、也 SHALL NOT 挑一个替代实体。

#### Scenario: 只有相同模板的新单位
- **WHEN** 当前帧里只有 `DataId` 相同但 `ObjectId` 不同的单位
- **THEN** 旧记忆解析失败，且不指向那个新单位

#### Scenario: 实体暂时缺失后又出现
- **WHEN** 同一个 `ObjectId` 先从帧里缺失、之后某帧重现
- **THEN** 缺失的那一帧解析失败，重现的那一帧可以直接解析，而记录本身从未发生过状态迁移

### Requirement: TargetMemorySnapshot 随帧原子发布

目标采样 SHALL 在帧发布之前完成，`TargetMemorySnapshot` SHALL 与对应的帧原子地一起发布，且发布之后不可变。使用方、selector、resolver 与时间轴 SHALL NOT 伪造用户选择、也 SHALL NOT 改写记忆；同一次 Update 里的所有回调 SHALL 观察到同一份快照。

#### Scenario: 构建帧期间用户目标变化
- **WHEN** 原子采样拿不到一致的 generation，且重试已用尽
- **THEN** 本帧的目标记忆分区报不可用，SHALL NOT 发布一份新旧记录混在一起的快照
