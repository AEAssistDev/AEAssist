## MODIFIED Requirements

### Requirement: Authoring diagnostics snapshot is available
系统 SHALL 在既有 diagnostics snapshot 中追加 authoring partition，包含 ControlPanel、Hotkeys、Host Preferences、Private Settings 的 availability、revision、snapshot publication、typed read、mutation、dispatch、migration、save/recovery 和 stale outcomes。记录仅含 owner、host ID、reason、revision、子系统内部 sequence/time 和脱敏 scalar，不得保留 private value、callback、exception、session 或 ALC；不得新增公共 frame 身份。

#### Scenario: UI 绘制累积 diagnostics
- **WHEN** rotation 被选中
- **THEN** Diagnostics 同时显示 execution、strategy/timeline 和 authoring partitions，任一 partition failure 不删除其他 partition

### Requirement: Lifecycle events are observable
系统 SHALL 保留 production execution 与 strategy/timeline 已定义 lifecycle events，并累积记录 authoring registry publication/closing、snapshot publication、hotkey edge/repeat clearing、writer transition 和 recovery。记录 SHALL 不改变 scheduling、timeline、input 或 persistence outcome。

#### Scenario: Rotation reload 关闭 authoring features
- **WHEN** active RotationSession 被替换
- **THEN** diagnostics 以 host values 记录 revoke/drain/ID cleanup 和 stale snapshot，同时保留 execution 与 timeline lifecycle history

### Requirement: Diagnostics failures do not break scheduling
系统 SHALL 隔离 diagnostics collection、formatting、storage 和 rendering，使其不改变 scheduler execution、strategy/timeline outcome、registry publication、input dispatch、migration 或 store commit。失败仅更新对应 partition failure state。

#### Scenario: Authoring diagnostic formatting 失败
- **WHEN** writer 或 hotkey record 无法格式化
- **THEN** authoring partition 标记 failure，而 execution、timeline、feature outcome 与 store state 不变
