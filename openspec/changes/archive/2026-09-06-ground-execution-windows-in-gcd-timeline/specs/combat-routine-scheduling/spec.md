## MODIFIED Requirements

### Requirement: Closed execution windows skip new action decisions
宿主 SHALL 根据动画锁、GCD queue window、读条、Submitted reservation、延迟、安全余量和从 GCD 时间线推导的 weave 容量（每插锁预算）计算 `CanSubmitGcd` 与 `CanSubmitOgcd`。当两者均为 false 时，系统 SHALL 跳过 Plan Execute、Always/GCD/oGCD resolver、目标选择和新提交，但 SHALL 继续 frame/event、Submitted 关联、timeline 观察、control 和 diagnostic。窗口关闭 SHALL 是正常等待，SHALL NOT 返回 `ErrorCode` 或记录 warning。系统 SHALL NOT 仅因动画锁大于零暂停整个战斗循环。

#### Scenario: 动画锁期间没有开放执行窗口
- **WHEN** 当前 `CanSubmitGcd` 和 `CanSubmitOgcd` 均为 false
- **THEN** 本次 Update 不调用动作决策 callback，但仍发布 frame/events 并处理 Submitted confirmation

#### Scenario: GCD queue window 在动画锁结束前开放
- **WHEN** `CanSubmitGcd` 为 true 且 `CanSubmitOgcd` 为 false
- **THEN** 系统只运行可产生 GCD 的决策路径，不运行 oGCD 路径

#### Scenario: 时间推导容量耗尽
- **WHEN** 短 GCD 窗口的物理可容纳插数已被确认插满（或窗口剩余时间容不下新插的锁预算）
- **THEN** `CanSubmitOgcd` 为 false，oGCD 决策路径跳过，且 GCD 排队段与 oGCD 车道不存在重叠开放区间
