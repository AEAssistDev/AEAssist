## MODIFIED Requirements

### Requirement: 宿主保存分类的最后选择
生产 Update 管线 SHALL 只从 MemApi 的 user-target observation stream 采样目标；来源必须是游戏报告的真实用户选中 transition，宿主程序设目标、resolver/Plan 目标、当前目标轮询和 target-memory 自身均不得产生 observation。有效 observation 更新 hostile、party member 或 friendly；每项只含非零 `ObjectId`、分类、观测单调时间、territory 与 runtime session。party member 同时更新 party/friendly；clear、programmatic 或无法分类 observation 不改写记忆。

#### Scenario: 用户选择 party member
- **WHEN** 生产目标采样观察到用户选中有效 party member
- **THEN** party 与 friendly 记录该 ObjectId，hostile 保持不变

#### Scenario: territory 切换
- **WHEN** territory identity 变化
- **THEN** 下一 frame 的三个目标记忆均为空且旧 ObjectId 不可解析

### Requirement: TargetMemorySnapshot 随 frame 原子发布
目标采样 SHALL 在 frame publication 前完成，`TargetMemorySnapshot` SHALL 与对应 frame 原子发布且之后不可变。consumer、selector、resolver 与 timeline SHALL NOT 伪造用户选择或改写记忆；同一 Update 的所有 callback SHALL 观察同一 snapshot。

#### Scenario: frame 构建期间用户目标变化
- **WHEN** 原子采样无法获得一致 generation 且重试耗尽
- **THEN** 本帧目标记忆分区报告 unavailable，不发布混合的新旧记录
