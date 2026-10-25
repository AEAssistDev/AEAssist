## Why

当前 CombatRoutine 已具备调度器、可回收 package session 和冻结目标等正确基础，但外部 Contracts、生产组合根与示例 ACR 尚未形成闭环：多个公开能力没有生产调用路径，外部 `CombatFrame` 缺少职业循环必需数据，部分生命周期和重载行为与文档不一致。需要以最小的统一边界补齐这些缺口，并删除误导性的遗留或未实现表面，避免继续在不可用 ABI 上累积设计。

## What Changes

- **BREAKING**：收紧 package ALC 的共享程序集边界，外部 ACR 只允许依赖 Contracts 和自身私有依赖；移除无必要的具体实现类型身份耦合与未接通的公开表面。
- **BREAKING**：扩充并收敛外部 `CombatFrame`、动作状态、作者状态和生命周期契约，使实际 ACR 可仅依赖 Contracts 完成基于帧的决策，并明确借用数据的 callback 有效期。
- 补齐动作提交后的 `Submitted/Confirmed/Rejected/TimedOut/Cancelled` 事件投递、目标记忆采样、冻结目标的最终验证与多事件源确认关联。
- 将 package 目录定义为不可分割事务边界；`ReloadAll` 独立准备全部目录后一次性交换完整 snapshot，删除缺失目录，失败目录保留其旧 publication，任何 reader 都不会看到逐包提交的中间状态。
- 将 authoring publication、strategy、timeline、variables 和 diagnostics 接入当前 rotation session 与每帧执行管线；未发布能力显式报告 unavailable。
- 完成 timeline 的作用域、原子 activation、named flow 分发和实体变量失效语义，避免“验证成功但静默不执行”。
- 收敛 hotkey 的战斗门控、冲突选择、消费和重复语义；不保留宿主无法兑现的声明字段。
- **BREAKING**：从 Contracts、Core、Demo 和规格中删除 `FullCustom` 及 renderer/context/预算/诊断表面，Standard closed schema 成为唯一作者 UI 边界。
- 删除无引用遗留类型、死 API、陈旧 UI 标签和无必要构建 workaround，改善复杂状态流格式与必要的简体中文注释。
- 将 ACR.Demo 改为真正依赖 frame、作者值、plan 和执行事件的最小验收 package，并按 Contracts、Core、适配器、外部 package 分层整理测试和 benchmark。
- 更新 CombatRoutine、Contracts、Demo 的 `AGENTS.md` 及 `docs` 下相关简体中文文档，使需求、ABI 和实际行为一致。

## Capabilities

### New Capabilities

无。

### Modified Capabilities

- `combat-routine-combat-snapshot`: 外部 package 获得完整、可用性明确且仅 callback 内有效的战斗快照。
- `combat-routine-rotation-loading`: package-directory 原子事务、依赖名称拒绝、`ReloadAll` 完整 snapshot 交换和 session 关闭行为。
- `combat-routine-scheduling`: attempt 生命周期事件、事件关联、单帧提交与失败终止语义。
- `combat-routine-targeting`: 冻结目标的最终 live 验证与零值目标语义。
- `combat-routine-target-memory`: 生产目标选择采样和 territory/runtime session 失效语义。
- `combat-routine-plans`: utility lane、暂停和 plan 时序语义。
- `combat-routine-runtime-control`: disabled、paused、stopped 与 package callback 的明确生命周期矩阵。
- `combat-routine-acr-authoring-context`: 作者值自动 publication、恢复竞争和 callback 读取语义。
- `combat-routine-control-panel`: schema 完整校验和作者值对决策回调可见。
- `combat-routine-hotkeys`: 实际战斗门控、重复、冲突和消费策略。
- `combat-routine-strategy-control`: session/scope/deadline 所有权、替换和消费状态。
- `combat-routine-trigger-timeline`: 生产组合、原子 activation、named flow、scope 和变量失效。
- `combat-routine-acr-ui-host`: 删除 FullCustom，Standard closed schema 成为唯一 package UI。
- `combat-routine-authoring-diagnostics`: 仅包含宿主纯值快照并接入生产诊断视图。
- `combat-routine-package-demo`: 使用真实外部 ABI 的可运行示例与端到端验收。
- `combat-routine-utility-actions`: package 可达且由 scheduler 独占提交的 Sprint、Potion 和 Item 请求。

## Impact

- 影响 `src/AEAssist4/Modules/CombatRoutine/` 的加载、调度、目标、authoring、strategy、timeline、hotkey 和 UI。
- 影响 `src/AEAssist4.CombatRoutine.Contracts/` 的公开 ABI；本变更发生在正式稳定发布前，不添加兼容垫片。
- 影响 `src/AEAssist.ACR.Demo/`，使其成为 Contracts 能力和生产组合的验收 package。
- 影响 CombatRoutine tests、benchmarks、DI 注册、MemApi 动作与目标适配接口。
- 更新 `docs/combat-routine-production-spec.md`、`docs/combat-routine-package-authoring.md`、需求调研结论及相关 `AGENTS.md`，全部使用简体中文。
