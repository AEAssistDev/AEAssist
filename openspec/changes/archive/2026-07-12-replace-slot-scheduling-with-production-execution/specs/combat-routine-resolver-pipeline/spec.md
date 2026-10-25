## ADDED Requirements

### Requirement: RotationSession owns ordered resolver lanes
Active RotationSession SHALL transactionally 注册有序 Always、GCD、oGCD lane。每条 lane SHALL 按 priority 和稳定 registration order 调用；重复 key SHALL 原子拒绝 candidate publication。

#### Scenario: Candidate 包含重复 resolver key
- **WHEN** registration commit 发现重复 key
- **THEN** commit 失败且 previous directory 保持 active

### Requirement: Resolver results are closed
Resolver SHALL 仅返回 `NoDecision`、`Execute`、`StopLane` 或 `StopForFrame`。`StopLane` SHALL 只停止当前 lane；`StopForFrame` SHALL 停止本帧后续 resolver；`Execute` SHALL 选择一个 intent 并停止本帧后续 resolver。每帧 SHALL 最多开始一次 game-action submission。

#### Scenario: GCD resolver 返回 StopLane
- **WHEN** 当前 GCD resolver 返回 StopLane
- **THEN** 后续 GCD resolver 不运行，但 eligible oGCD lane 可运行

### Requirement: Resolver exception policy is closed
每个 resolver SHALL 声明 `Continue` 或 `Disable`。异常时 Continue SHALL 运行下一 resolver；Disable SHALL 在当前 publication 内幂等禁用该 resolver。异常 SHALL 记录有界值 diagnostic，且不得逃逸 execution phase。

#### Scenario: Resolver 使用 Disable 策略抛出异常
- **WHEN** resolver callback 抛出异常
- **THEN** 本次及后续 frame 不再调用它，其他 resolver 继续按序运行

### Requirement: Candidate selection remains local
Resolver MAY 在内部选择候选，但 host SHALL NOT 跨 resolver 比较 score，也 SHALL NOT 暴露通用 intent submission API。

#### Scenario: 后续 resolver 有更高内部 score
- **WHEN** 较早 resolver 已返回 Execute
- **THEN** 后续 resolver 不运行且结果不被替换
