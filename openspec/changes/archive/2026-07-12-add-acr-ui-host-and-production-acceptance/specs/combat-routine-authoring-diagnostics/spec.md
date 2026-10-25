## ADDED Requirements

### Requirement: Aggregate diagnostics 组合 provider snapshot
聚合服务 SHALL 读取 package/session、runtime、execution、strategy/timeline、authoring、UI 和 unload provider 的当前 immutable snapshot，并按 section 返回宿主值。聚合层 SHALL NOT 创建全局 sequence、correlation envelope 或跨 provider event ledger。

#### Scenario: Provider 正常
- **WHEN** 多个 provider 有当前 snapshot
- **THEN** 聚合结果保留各 section 自己的 version 和 dropped count

#### Scenario: Provider 故障
- **WHEN** 一个 provider 抛出或不可用
- **THEN** 仅该 section 标记 unavailable，其他 section 和 execution 继续

### Requirement: Renderer diagnostics 可卸载
UI section SHALL 包含模式、renderer key、health、滚动预算摘要、可选 probe 结果、fault reason 和 reload 状态。snapshot SHALL 仅保留有界宿主标量，不得保留 exception、delegate、context、assembly、ALC 或 package object。

#### Scenario: Fault 后卸载
- **WHEN** renderer fault 后 rotation 被卸载
- **THEN** 标量诊断可保留且旧 ALC 可回收
