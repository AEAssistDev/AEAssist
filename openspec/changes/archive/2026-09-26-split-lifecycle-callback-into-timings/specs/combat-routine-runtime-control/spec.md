## MODIFIED Requirements

### Requirement: Runtime stop and pause are explicit
callback/runtime delivery matrix SHALL 为：Running 允许 Enter（仅选择时）、Update、NamedCommand、PlanStep、resolver 和 execution-event；Paused 只继续宿主 frame/timeline observation 与 attempt correlation，不调用任何 package callback，期间产生的 execution-event永久丢弃；Disabled 不保持 active rotation且不调用 callback，disable 时先 revoke、取消 owned work、Exit，enable 后重新选择并 Enter；Stopped 保持 publication 但无 active execution callback，stop 时先 revoke、取消 owned work并投递 revoke 前已取得 lease 可安全接收的 Cancelled，然后 Exit，restart 创建新 epoch 并 Enter。close/replacement 使用 revoke、drain、cancel/cleanup、Exit、release、unload 顺序；每个 lifecycle callback每个 transition 至多一次。

**生命周期只有 Enter / Exit / Update 三个时机**：Reset SHALL NOT 作为独立时机投递（它在收掉之前也永远紧跟 Exit 出现在同一个调用点上，作者无法区分两者）。生命周期回调按时机各自独立注册，所以"某个时机的回调没被声明"与"该时机被投递但无人接收"是同一件事，宿主 SHALL NOT 为此报错或补位。

#### Scenario: pause 时收到 confirmation
- **WHEN** paused 状态下 Submitted attempt 收到兼容确认
- **THEN** attempt 进入 Confirmed，但 pause 期间不调用 package execution-event callback且恢复后不补发

#### Scenario: disabled 后重新启用
- **WHEN** runtime 从 disabled 变为 enabled 且当前 publication 仍存在
- **THEN** 宿主按正常选择语义调用新 Enter，不复用 disabled 前 callback 状态

#### Scenario: stop 后 restart
- **WHEN** stopped runtime 重新启动
- **THEN** 创建新 epoch 并重新 Enter，旧 lease、attempt、plan、activation 和事件均不可见

#### Scenario: Stop 只投一次退出通知
- **WHEN** 宿主对 active rotation 执行 stop（或 disable、close）
- **THEN** 该 rotation 收到恰好一次 Exit，SHALL NOT 先收到一次 Reset
