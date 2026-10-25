## MODIFIED Requirements

### Requirement: Runtime stop and pause are explicit
callback/runtime delivery matrix SHALL 为：Running 允许 Enter（仅选择时）、BattleUpdate、NamedCommand、PlanStep、resolver 和 execution-event；Paused 只继续宿主 frame/timeline observation 与 attempt correlation，不调用任何 package callback，期间产生的 execution-event 永久丢弃；Disabled 不保持 active rotation且不调用 callback，disable 时先 revoke、取消 owned work、Reset、Exit，enable 后重新选择并 Enter；Stopped 保持 publication 但无 active execution callback，stop 时先 revoke、取消 owned work并投递 revoke 前已取得 lease 可安全接收的 Cancelled，然后 Reset、Exit，restart 创建新 epoch并 Enter。close/replacement 使用 revoke、drain、cancel/cleanup、Exit、release、unload 顺序；每个 lifecycle callback 每个 transition 至多一次。

#### Scenario: pause 时收到 confirmation
- **WHEN** paused 状态下 Submitted attempt 收到兼容确认
- **THEN** attempt 进入 Confirmed，但 pause 期间不调用 package execution-event callback且恢复后不补发

#### Scenario: disabled 后重新启用
- **WHEN** runtime 从 disabled 变为 enabled 且当前 publication 仍存在
- **THEN** 宿主按正常选择语义调用新 Enter，不复用 disabled 前 callback 状态

#### Scenario: stop 后 restart
- **WHEN** stopped runtime 重新启动
- **THEN** 创建新 epoch并重新 Enter，旧 lease、attempt、plan、activation 和事件均不可见

## REMOVED Requirements

### Requirement: Runtime snapshot exposes ACR page and renderer health
**Reason**: FullCustom renderer 和 renderer health 已从产品删除。
**Migration**: Runtime snapshot 只报告 Standard publication 状态。

### Requirement: Renderer failure does not alter combat runtime control
**Reason**: 不再存在 package renderer callback。
**Migration**: 无。
