## ADDED Requirements

### Requirement: 宿主保存分类的最后选择
宿主 SHALL 分别保存 hostile、party member 和 friendly 的最后用户选择。每项 SHALL 只包含 `ObjectId`、分类、观测时间和领地。party member 选择 SHALL 同时更新 party 与 friendly；清除选择 SHALL 不改写记忆。territory 或相关 runtime session 切换 SHALL 使全部记录失效。

#### Scenario: 选择 party member
- **WHEN** 用户选择一个 party member
- **THEN** party 与 friendly 记录该 `ObjectId`，hostile 保持不变

### Requirement: 目标记忆按当前 frame 解析
解析 SHALL 在当前 frame 中校验记录的 `ObjectId`、分类、领地和 party membership。失败 SHALL 返回封闭失败码，SHALL NOT 修改记录、维护 validity/recovery 状态机、跨类别查找或选择替代实体。

#### Scenario: 只有相同模板的新单位
- **WHEN** 当前 frame 只有相同 `DataId` 但不同 `ObjectId` 的单位
- **THEN** 旧记忆解析失败且不指向新单位

#### Scenario: 实体暂时缺失后重现
- **WHEN** 同一 `ObjectId` 先从 frame 缺失又在后续 frame 重现
- **THEN** 缺失帧解析失败，重现帧可直接解析，记录本身从未发生状态转换

### Requirement: TargetMemorySnapshot 随 frame 原子发布
目标记忆快照 SHALL 与 frame 原子发布且发布后不可变。consumer SHALL NOT 伪造用户选择或改写记忆。

#### Scenario: selector 返回实体
- **WHEN** selector 返回一个 `ObjectId`
- **THEN** 目标记忆保持不变
