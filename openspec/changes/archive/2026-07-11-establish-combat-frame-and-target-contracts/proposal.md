## 原因

现有 CombatRoutine 依赖可变查询、隐式当前目标和回退，无法保证一次决策使用同一批事实，也没有统一运行时实体与模板身份。

## 变更内容

- 建立仅在当前 Update callback 内有效的只读不可变 `CombatFrame`；宿主内部完成构建并发布，预热和容量稳定后正常 Update 发布与读取为 `0 B/update` 托管 GC allocation。
- 在 `CombatFrame` 中统一提供 `CombatEventBatch`，完整记录两次 Update 之间发生的事件；状态最终相同也不得折叠中间事件。
- 统一以 `ObjectId` 标识游戏运行时单位，以 `DataId` 标识单位模板。
- 目标记忆只保存最后选择的 `ObjectId`、分类、时间和领地；解析时按当前 frame 校验。
- 用封闭 `ActionTarget` 和 `ResolvedActionTarget` 替换隐式目标模型；目标解析是动作执行流程的一步，失败使用统一 `ActionExecutionResult.Error(ErrorCode)`，不建立独立目标失败模型。
- 明确纯选择与几何规则。
- **BREAKING**：移除 `TargetType`、当前目标、目标的目标、auto-target、fallback、`ActionTarget.Dynamic` 和槽位执行目标 API。

## 能力

### 新增能力
- `combat-routine-combat-snapshot`：不可变战斗帧、事件批次、采样与发布契约。
- `combat-routine-target-memory`：分类的最后选择记忆。

### 修改能力
- `combat-routine-targeting`：显式目标、冻结解析结果和统一动作错误码。
- `combat-routine-target-selection`：仅基于当前 frame 的确定性选择。
- `combat-routine-runtime-control`：删除 auto-target 设置。

## 影响

- 后续实现影响公共契约、MemApi 采样适配器、Simulator 和测试。
- 外部 ACR 必须迁移并重新编译，不提供兼容层。
- scheduler 与 action execution 不属于本 change。
