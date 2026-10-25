## ADDED Requirements

### Requirement: 目标选择是纯 CombatFrame 操作
selector SHALL 只读取一个不可变 `CombatFrame` 和显式值输入，返回 `ObjectId` 或强类型无结果。它 SHALL NOT 查询 MemApi、修改记忆、修改宿主目标或提交动作。

#### Scenario: 选择敌对目标
- **WHEN** 调用方提供敌对过滤器和排序
- **THEN** selector 仅从当前 frame 返回匹配 `ObjectId` 或无结果

### Requirement: 选择结果确定且不回退
选择 SHALL 使用显式完整排序，并最终以 `ObjectId` 决胜。相同输入 SHALL 产生相同结果，不受存储顺序影响。无候选时 SHALL NOT 使用当前目标、记忆或自动回退。

#### Scenario: 候选存储顺序变化
- **WHEN** 同一候选集合以不同顺序提供
- **THEN** selector 返回相同 `ObjectId`

### Requirement: 后续验证不重新选择
selector 返回 `ObjectId` 后，后续宿主边界 SHALL 只验证该 `ObjectId`，SHALL NOT 重新选择或替换实体。

#### Scenario: 所选实体过期
- **WHEN** 当前宿主对象表中不存在同 `ObjectId` 的可用单位
- **THEN** 验证失败且不选择替代项

## REMOVED Requirements

### Requirement: 运行时目标选择服务可用
**原因**：旧服务包含隐式当前目标和回退。
**迁移**：在当前 frame 上执行纯选择。

### Requirement: 目标选择保持由 MemApi 支持
**原因**：实时查询会破坏同帧一致性。
**迁移**：先采样 frame，再从 frame 选择。

### Requirement: 目标选择具有最小配置
**原因**：全局 auto-target 已删除。
**迁移**：调用方显式提供策略。
