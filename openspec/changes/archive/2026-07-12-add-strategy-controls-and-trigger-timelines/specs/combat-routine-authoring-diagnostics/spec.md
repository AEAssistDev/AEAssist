## MODIFIED Requirements

### Requirement: Authoring diagnostics snapshot is available
系统 SHALL 保留既有有界 diagnostics snapshot，并新增独立 `strategyTimeline` partition。该 partition SHALL 记录 binding、event match、condition、trigger、activation publication、scope、control、provenance token、NamedPlan/NamedCommand、variable persistence 与容量结果；记录仅含宿主 ID、version、封闭 reason 和有界标量。

#### Scenario: actual action 被拒绝
- **WHEN** replacement 后 AuthorizationObligation 不满足
- **THEN** 记录 token flags、required/actual capabilities、policy version 和 terminal reason

### Requirement: Lifecycle events are observable
系统 SHALL 在既有 lifecycle/attempt/Plan/invocation 计数之外，恰好一次记录 trigger activation、scope close、control consumption terminal transition 和 variable recovery transition；重复报告不得重复递增。

#### Scenario: 重复完成报告
- **WHEN** 已 Completed 的 control 再次收到报告
- **THEN** 状态与计数不变并记录有界 duplicate-terminal reason

### Requirement: Diagnostics failures do not break scheduling
既有隔离要求 SHALL 扩展至 `strategyTimeline` partition。禁用时未变化帧不得产生可归因分配；启用时固定 ring overflow SHALL 覆盖 oldest 并递增饱和 `ulong` dropped count。格式化、异常文本和持久化报告不得在 execution phase 内运行，且不得保留 exception、delegate、`InvocationLease`、Type、frame/batch 引用、session、ALC 或包对象。

#### Scenario: callback 抛出
- **WHEN** 通过 InvocationLease 调用的包 callback 抛出
- **THEN** catch 内立即映射封闭 reason/value，finally 释放 lease，诊断不保留异常或 callback cell
