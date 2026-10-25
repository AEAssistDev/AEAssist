# combat-routine-resolver-pipeline Delta Specification

## MODIFIED Requirements

### Requirement: RotationSession owns ordered resolver lanes
Active RotationSession SHALL transactionally 注册有序 Always、GCD、oGCD lane。每条 lane SHALL 按 priority 和稳定 registration order 调用；重复 key SHALL 原子拒绝 candidate publication。每次 invocation SHALL provide immutable current-session context containing stable rotation identity, `SessionId`, lane, resolver key, registration sequence, and execution epoch. Production Bard SHALL 能以声明顺序表达 plan/forced safety、utility、burst/song、DoT、resource/proc 和 filler 优先级，而宿主 SHALL NOT 将该职业顺序硬编码为全局状态。

#### Scenario: Candidate 包含重复 resolver key
- **WHEN** registration commit 发现重复 key
- **THEN** commit 失败且 previous directory 保持 active

#### Scenario: Resolver session closes during update
- **WHEN** the owning RotationSession closes before its selected intent reaches submission
- **THEN** current-session ownership prevents submission and no work migrates to the replacement session

### Requirement: Resolver results are closed
Resolver SHALL 仅返回 `NoDecision`、`Execute`、`StopLane` 或 `StopForFrame`。`NoDecision` MAY include a bounded diagnostic reason describing unavailable facts or an intentional Bard hold; it SHALL NOT contain deferred work. `StopLane` SHALL 只停止当前 lane；`StopForFrame` SHALL 停止本帧后续 resolver；`Execute` SHALL 选择一个 catalog-backed intent with explicit target/window preference and 停止本帧后续 resolver。每帧 SHALL 最多开始一次 game-action submission，priority request、Plan 和 resolver SHALL 汇入同一 scheduler submission gate。

#### Scenario: GCD resolver 返回 StopLane
- **WHEN** 当前 GCD resolver 返回 StopLane
- **THEN** 后续 GCD resolver 不运行，但 eligible oGCD lane 可运行

#### Scenario: Bard intentionally holds a proc
- **WHEN** burst policy requires preserving an available proc and no action should be selected
- **THEN** the resolver returns NoDecision with a closed hold reason and no submission occurs
