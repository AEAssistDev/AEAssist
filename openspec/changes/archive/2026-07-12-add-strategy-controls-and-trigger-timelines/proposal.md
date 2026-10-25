## 原因

生产执行需要强类型策略控制和确定性的事件触发时间线，同时保持 execution 为唯一动作执行入口。

## 变更内容

- 新增六类强类型 StrategyControl；Plan 仅支持 `Allow|Hold`。
- provenance 使用宿主签发的固定大小 token，携带 session、epoch、origin flags、capabilities 和 policy version。
- condition 使用封闭 AST，只读取当前 `CombatFrame` 和其中的 `CombatEventBatch`。
- trigger 仅支持 `OnRise|WhileTrue|OnEvent`，重复策略仅支持 `OncePerScope|Cooldown`。
- activation 在验证完整 candidate 后原子发布，不规定具体 swap、分配或日志实现。
- timeline variable 删除 `Bytes`；`Entity` 仅为瞬态值，不得持久化。
- timeline variable 的数据 ownership 仍属于本 change，后续可复用共享 JSON 存储基础设施。

## 能力

### 新增能力
- `combat-routine-strategy-control`
- `combat-routine-trigger-timeline`

### 修改能力
- `combat-routine-scheduling`
- `combat-routine-runtime-control`
- `combat-routine-authoring-diagnostics`

## 边界

- 不重定义 event identity、`ActionTarget`、Plan、resolver、提交、session、ALC 或 `InvocationLease`。
- 不新增第二 execution pump、任意脚本、通用动作提交或 authoring store。
