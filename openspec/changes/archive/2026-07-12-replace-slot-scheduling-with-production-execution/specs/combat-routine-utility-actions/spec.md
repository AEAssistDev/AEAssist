## ADDED Requirements

### Requirement: Utility capabilities are fixed and allowlisted
Public utility surface SHALL 仅包含 Sprint、Potion、Item。每种 capability SHALL 固定参数 schema、目标规则和 action/item allowlist；caller SHALL NOT 提供 raw action ID、任意 item/target、delegate、intent 或 custom kind。

#### Scenario: 请求未授权 Item
- **WHEN** item key 不在 allowlist
- **THEN** 请求被拒绝且不创建 attempt

### Requirement: Countdown action is a Plan step
倒计时动作 SHALL 由显式 Plan 的 Wait/Execute step 表达。Utility API SHALL NOT 预插入或排队 offset action。

#### Scenario: 倒计时达到阈值
- **WHEN** Wait 条件首次满足
- **THEN** Plan 推进到对应 utility Execute step

### Requirement: Controlled utilities use normal attempts
Sprint、Potion、Item SHALL 解析为普通 intent，并使用相同的 final validation、window、每帧提交上限、`ActionAttempt`、`CombatEventBatch` correlation、pause/stop 和 diagnostic。系统 SHALL NOT 为 utility 定义通用 closed host work 或 priority bypass。

#### Scenario: Potion 已提交后 stop
- **WHEN** stop 发生
- **THEN** attempt 恰好一次进入 Cancelled，late receipt 不得确认它

## REMOVED Requirements

### Requirement: Utility actions use service APIs
**Reason**: Generic service API 可插入任意 forced work。
**Migration**: 使用 Sprint、Potion 或 Item capability。

### Requirement: Countdown actions can be preinserted
**Reason**: Countdown queue insertion 被 Plan Wait/Execute 替代。
**Migration**: 在 Plan 中声明 threshold condition。

### Requirement: Hotkey queue actions are supported minimally
**Reason**: 任意 Slot payload 绕过 capability 与 PlanRequest。
**Migration**: 授权输入调用 NamedPlan、NamedCommand 或具体 utility。
