## MODIFIED Requirements

### Requirement: Utility capabilities are fixed and allowlisted
Contracts 的 `RotationContext` SHALL 直接提供 Sprint、Potion 与 Item 三种 session-scoped request，且每种使用固定纯值参数 schema、目标规则与 host allowlist。caller SHALL NOT 提供 raw action ID、任意 item/target、delegate、intent 或 custom kind。未配置或当前 rotation 不可使用的 endpoint SHALL 返回明确 `Unavailable(NotConfigured|NotPublished)` 或 `Rejected`，不得静默丢弃。

#### Scenario: Package 请求 Sprint
- **WHEN** active rotation 通过 Contracts 的 Sprint capability 发出合法请求
- **THEN** 请求进入当前 scheduler 的普通 utility lane，而非旁路动作 API

#### Scenario: 请求未授权 Item
- **WHEN** item key 不在 host allowlist
- **THEN** 请求被拒绝且不创建 attempt

### Requirement: Controlled utilities use normal attempts
Sprint、Potion、Item SHALL 由 `CombatScheduler` 独占解析与提交，并使用相同 final live validation、实际 GCD/oGCD window、每帧一次提交 gate、`ActionAttempt`、`CombatEventBatch` correlation、pause/stop 与 diagnostics。package endpoint SHALL 只创建值 request，不得直接调用 MemApi；接受 request 不表示动作确认，只有游戏 request 返回 true 才创建 Submitted attempt。系统 SHALL NOT 为 utility 提供 priority bypass、独立 queue 或自动 retry。

#### Scenario: Potion 与 resolver 同帧竞争
- **WHEN** scheduler 已为 Potion 成功提交游戏 request
- **THEN** 本帧 resolver 不再提交动作，Potion attempt 等待后续事件确认

#### Scenario: Potion 已提交后 stop
- **WHEN** stop 发生且 Potion attempt 仍为 Submitted
- **THEN** attempt 恰好一次进入 Cancelled，晚到回执不得确认它
