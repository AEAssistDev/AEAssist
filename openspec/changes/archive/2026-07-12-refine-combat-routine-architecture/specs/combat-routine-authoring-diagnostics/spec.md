## MODIFIED Requirements

### Requirement: Authoring diagnostics snapshot is available
系统 SHALL 在 production diagnostics snapshot 中提供 authoring partition，包含当前 selected rotation 的 ControlPanel、Hotkeys、Host Preferences、Private Settings、strategy、timeline 与 Standard UI 的 publication/read/mutation/dispatch/save outcomes。每个 section SHALL 使用 profile 的固定 ring capacity，满时丢弃 oldest 并增加 dropped count。记录只含稳定 owner identity、`SessionId`、host-issued ID、封闭 reason、revision、sequence/time、计数和脱敏 scalar；未注册或未发布的 section SHALL 显示 `Unavailable(NotPublished)`，不得引用未定义 capability、required/actual authorization 或 policy 模型。

#### Scenario: Timeline 未发布
- **WHEN** selected rotation 没有活动 timeline binding
- **THEN** diagnostics 的 timeline section 显示 unavailable，execution 与 authoring 其他 section 仍可用

#### Scenario: section 容量耗尽
- **WHEN** authoring section 新记录超过 profile capacity
- **THEN** 丢弃 oldest、保留 newest 并增加该 section dropped count

### Requirement: Aggregate diagnostics 组合 provider snapshot
聚合服务 SHALL 在生产 CombatRoutine 诊断视图读取 package/session、runtime、execution、strategy/timeline、authoring、UI 与 unload provider 的当前 immutable snapshot，并按 section 返回宿主纯值。聚合层 SHALL NOT 创建全局 sequence、correlation envelope、跨 provider ledger 或 package DTO；单一 provider 故障 SHALL 只使对应 section unavailable。

#### Scenario: UI 打开 selected rotation diagnostics
- **WHEN** 用户查看当前 rotation 的生产诊断视图
- **THEN** 视图显示各 provider 当前 section、各自 version 与 dropped count，且不触发 package callback

#### Scenario: Provider 故障
- **WHEN** strategy provider 抛出或不可用
- **THEN** 仅 strategy/timeline section 标记 unavailable，其他 section 与 execution 继续

## REMOVED Requirements

### Requirement: Renderer diagnostics 可卸载
**Reason**: FullCustom renderer 已删除，不再存在 renderer health/probe/budget 诊断。
**Migration**: UI section 只保留 Standard publication 纯值结果。
