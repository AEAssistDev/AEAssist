## MODIFIED Requirements

### Requirement: Execute step binds ActionAttempt
Execute step SHALL 通过 scheduler 唯一 submission gate 执行。closed execution window SHALL 保持当前 step；目标解析、live validation 或游戏 request false SHALL 以对应固定 `PlanAbortReason` 立即 Abort；只有 request true 创建 Submitted 后才绑定 attempt，Confirmed 后推进，Rejected/TimedOut/Cancelled SHALL Abort。callback 返回非法 `PlanStepResult` 或抛出 SHALL 以 `CallbackFault` Abort。Plan SHALL NOT retry、skip 或 fallback；Wait 在 pause 时不推进，恢复后重判原 step。

#### Scenario: Utility Execute 绑定 attempt
- **WHEN** Plan 的 Execute step 请求 Sprint、Potion 或 Item 且 request 返回 true
- **THEN** step 绑定普通 Submitted attempt，并仅在其 Confirmed 后推进

#### Scenario: pause 跨过 Wait 截止点
- **WHEN** Plan 停在 Wait 且 pause 期间条件变为 true
- **THEN** pause 期间不推进，恢复后的 Update 重新判断并至多推进一次

### Requirement: Plan and utility lanes share execution timing
Plan 中的普通动作与 utility 动作 SHALL 分别服从其实际 action kind 的 GCD/oGCD execution window、每帧提交上限和当前 Submitted reservation。Plan SHALL NOT 因被显式请求而绕过 closed window；window 关闭属于等待且不 Abort。

#### Scenario: Utility lane 窗口关闭
- **WHEN** active Plan 下一步是 Potion 且对应提交窗口未开放
- **THEN** Plan 保持当前 step，不创建 attempt、不报告动作失败
