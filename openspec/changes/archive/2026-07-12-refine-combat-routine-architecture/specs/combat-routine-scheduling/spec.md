## MODIFIED Requirements

### Requirement: Each frame submits at most one action
Plan、resolver 与 Sprint/Potion/Item SHALL 共享 scheduler 唯一 submission gate。每个 frame SHALL 最多调用一次游戏动作 request；提交前 SHALL 以当前 live host state 最终验证冻结目标、距离、视线、动作状态和对应 GCD/oGCD window。解析、验证或 request 返回 false SHALL 产生固定失败码、终止本帧新动作执行，且 SHALL NOT fallback、自动重试或创建 `ActionAttempt`。

#### Scenario: 最终 live 验证失败
- **WHEN** resolver 的候选在 callback 后目标已不可用
- **THEN** 本帧以固定错误码终止且不提交、不重选目标、不创建 attempt

#### Scenario: Plan 已提交动作
- **WHEN** active Plan 在本帧成功调用游戏动作 request
- **THEN** 本帧 resolver 和 utility 不得再提交第二个 request

### Requirement: Lifecycle and execution events are exactly once
一次游戏动作 request 返回 true 后，宿主 SHALL 创建唯一 attempt 并按状态机投递 `Submitted`，随后仅可恰好一次进入 `Confirmed`、`Rejected`、`TimedOut` 或 `Cancelled` terminal 状态。active RotationSession SHALL 按 execution 顺序接收 attempt transition、Plan terminal、named request terminal 与适用 lifecycle 纯值事件；接受请求 SHALL NOT 等同确认。stop、session replacement 或 owner close SHALL 取消仍为 Submitted 的 attempt；晚到事件 SHALL NOT 改写 terminal 状态。

#### Scenario: 动作在下一帧确认
- **WHEN** frame N request 返回 true 且 frame N+1 收到兼容确认事件
- **THEN** 同一 attempt 依次且各一次投递 Submitted 与 Confirmed

#### Scenario: Submitted attempt 超时
- **WHEN** deadline 到达且没有兼容 terminal 事件
- **THEN** attempt 恰好一次进入 TimedOut 并向当前 session 投递该事件

### Requirement: Attempt correlation combines supported event sources
宿主 SHALL 只使用 frame 中唯一 `CombatEventBatch` 将 Submitted attempt 与 request receipt、action effect、cast、cancel 和 reject 等受支持事件源关联。关联 SHALL 同时校验 execution epoch、实际 action、冻结目标、时间窗口及可用 source identity；证据不足或互相冲突 SHALL 保持 Submitted 直到 deadline，而非猜测确认。已 terminal attempt SHALL 忽略晚到或重复事件。

#### Scenario: 回执与效果共同确认
- **WHEN** request receipt 与 action effect 均匹配同一 Submitted attempt
- **THEN** 宿主只产生一次 Confirmed transition

#### Scenario: 旧 epoch 收到晚到效果
- **WHEN** stop 后新 epoch 的 batch 收到旧 attempt 的效果事件
- **THEN** 该事件不得确认或改变任何新 epoch attempt

### Requirement: Submission failure stops the current frame
任一候选进入目标解析或最终提交阶段后发生失败，scheduler SHALL 停止本帧剩余 Plan、resolver 与 utility 新动作路径，同时继续 diagnostics 与既有 Submitted correlation。下一 Update 可由 package 基于新 frame 重新决策，但宿主 SHALL NOT 保存失败候选作为 blocker 或 retry work。

#### Scenario: MemApi 拒绝 request
- **WHEN** 游戏动作 request 返回 false
- **THEN** 本帧剩余动作决策停止且下一帧不存在宿主自动重试
