## ADDED Requirements

### Requirement: 断条归因与停手抑制原因可观测
Debug RPC 状态投影与裁决寄存器（`verdicts`）SHALL 暴露最近一次读条被打断或取消的明确归因（区分因玩家移动打断、因目标死亡打断、因重复复活/主动取消打断以及因外部机制强断），并在调度状态日志与状态投影中明确输出当前帧的动作抑制标志（`ActionsSuppressed`），使排查者能够区分“外部机制或状态主动停手”与“窗口卡死”。

#### Scenario: 查询最近一次断条归因
- **WHEN** 玩家在战斗中因移动或目标死亡触发读条打断且诊断门控处于开启状态，调用方查询 Debug RPC 的 `verdicts` 投影
- **THEN** 响应中包含最近一次断条事件及其明确归因类别与发生时刻

#### Scenario: 外部机制触发停手时查询状态与日志
- **WHEN** 宿主因 BMR 热病/特殊机制或禁咏唱状态激活了 `ActionsSuppressed`
- **THEN** 调度状态变更日志（`ACR state:`）与 Debug RPC 状态投影均如实反映 `suppressed=true`（`actionsSuppressed: true`），不会误判为未知卡死
