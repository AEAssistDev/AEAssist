## MODIFIED Requirements

### Requirement: Weave budget reserves submitted work
提交的 oGCD SHALL 立即占用 weave budget，直到观察到 attempt terminal 或对应 reset。后续 resolver SHALL 观察该 reservation，且不得因确认延迟产生额外 weave。已确认 weave SHALL 只统计属于当前 GCD cycle 的 attempt；`ActionAttempt` SHALL 携带提交时所在的 GCD cycle 身份。计数 SHALL NOT 跨 GCD cycle 累积：上一 cycle 的已确认/终态 attempt SHALL NOT 扣减当前 cycle 的 budget 或改变插槽资格。

#### Scenario: 第一发 oGCD 尚未确认
- **WHEN** 同一 GCD cycle 评估另一发 oGCD
- **THEN** 可用 budget 已扣除第一发的 reservation

#### Scenario: 上一周期的 weave 已确认
- **WHEN** 新的 GCD cycle 中评估 oGCD，而上一 cycle 有 2 个已确认 weave
- **THEN** 已确认计数只反映当前 cycle，budget 不被上一 cycle 扣减，oGCD 车道照常开放

### Requirement: ExecutionWindow separates GCD and oGCD availability
`ExecutionWindow` SHALL provide `CanSubmitGcd`, `CanSubmitOgcd`, current real GCD cycle identity, GCD remaining / duration / queue-open milliseconds, animation-lock remaining milliseconds, latency and safety margin, the per-weave lock budget (`WeaveLockBudgetMs`), the time-derived weave capacity (`WeavesThatFit`), exact remaining weave budget, `BurstWindowEligible`（后半窗口相位）, and eligibility for late weave, policy-controlled third weave, and cross-GCD wait. Window preference SHALL be a closed value allowing any safe weave（最早安全插槽）, late weave（后半窗口）, policy-controlled third weave, or wait-until-next-GCD; preference SHALL NOT mutate host weave counters or force a closed window open. 宿主 SHALL 使用当前动画锁、GCD queue window、读条、Submitted reservation、延迟、安全余量与时间推导容量计算这些值。尚未获得足够确认信息的 Submitted 动作 SHALL 保留 reservation，并关闭可能冲突的 lane，直到事件、动画锁观测或 terminal 状态允许重新计算。序数式 first/second weave 资格 SHALL 删除：同窗口多插顺序由单帧单提交与 reservation 保证，不再由偏好枚举表达。

#### Scenario: Submitted 动作尚未确认
- **WHEN** request 已成功但尚无足够事件或动画锁观测确定下一窗口
- **THEN** 冲突 lane 保持关闭，基础 Update 和确认关联继续运行

#### Scenario: Bard requests late weave only
- **WHEN** the second-half window has not opened but latency and lock leave safe time for a weave
- **THEN** the late-weave preference remains ineligible and no action is submitted

#### Scenario: Third weave policy is disabled
- **WHEN** an intent prefers a third weave and host policy disallows triple weaving
- **THEN** the intent waits or expires according to its owner semantics without changing host weave count

## ADDED Requirements

### Requirement: GCD cycle identity follows real GCD boundaries
宿主 SHALL 通过 GCD 剩余时间投影结束点（`now + remaining`）的回绕推进 `GcdCycle`，SHALL NOT 使用墙钟除以 GCD 时长合成周期号。排队裁剪与采样抖动（投影结束点小幅前移）SHALL NOT 推进周期；战斗外 GCD 归零后重新开始 SHALL 恰好推进一次。`WaitUntilNextGcd` 与 plan 的跨周期等待 SHALL 使用该周期身份。

#### Scenario: GCD 被排队裁剪
- **WHEN** 下一 GCD 经排队提前约 100ms 开始（投影结束点小幅前移）
- **THEN** `GcdCycle` 不变

#### Scenario: 战斗外归零后再起
- **WHEN** GCD 剩余归零（战斗结束/停手）后玩家重新进入战斗
- **THEN** `GcdCycle` 恰好 +1

### Requirement: Weave capacity derives from the GCD timeline
宿主 SHALL 以每插动画锁预算 `WeaveLockBudgetMs` 从 GCD 时间线推导物理可容纳插数：`WeavesThatFit = max(0, ⌊(GcdRemaining − AnimationLock − Latency − SafetyMargin) / WeaveLockBudget⌋)`（动画锁期间插槽窗口尚未开始；最后一插须为自身锁、延迟与余量留出 GCD 结束前的空间）。`RemainingWeaveCapacity = max(0, min(WeavesThatFit, 策略上限) − 已确认 − 已提交)`，其中 `MaxWeaves`/`AllowTripleWeave` SHALL 只作为策略上限。`RemainingWeaveCapacity > 0` SHALL 是 `CanSubmitOgcd` 的必要条件并取代独立的 late-safety 布尔；因此 oGCD 车道与 GCD 排队窗口 SHALL NOT 重叠开放。可容纳插数 SHALL 随 GCD 时长变化（约 1.5s 窗口 1 插、2.0s 2 插、3.0s 3 插），SHALL NOT 是固定配置值。

#### Scenario: 不同 GCD 时长的容量
- **WHEN** GCD 总时长分别为 1.5 / 2.0 / 2.5 / 3.0 秒，动画锁清零后评估首个插槽
- **THEN** `WeavesThatFit` 按时间推导给出约 1 / 2 / 2~3 / 3，而非固定配置值

#### Scenario: GCD 排队段内不再开放 oGCD
- **WHEN** `GcdRemaining` 落在 GCD 排队窗口（≤ queue-open ms）与每插锁预算迟边界之间
- **THEN** `CanSubmitOgcd` 为 false，oGCD 不顶迟已排队的下一 GCD

#### Scenario: 策略上限低于物理容量
- **WHEN** 宿主策略上限为 2 而长 GCD 窗口物理可容纳 3 插
- **THEN** `RemainingWeaveCapacity` 以策略上限封顶，第三插偏好保持不可用

### Requirement: Late weave gates on the second-half window
`WindowPreference` SHALL 含 `LateWeave`：意图仅在 `CanSubmitOgcd` 且 `BurstWindowEligible`（`GcdRemaining ≤ (GcdDuration − GCD 后摇估计) / 2`）时放行。窗口未到 SHALL 是正常等待：不产生 `ErrorCode`、不创建 attempt、不跨帧保留 intent（resolver 下一帧重新决策）。序数偏好 `FirstWeave`/`SecondWeave` SHALL 删除；`AnySafe` SHALL 表示最早安全插槽。

#### Scenario: 爆发 buff 在窗口前半段
- **WHEN** 2.5s GCD 剩余 1.4s 时提交 `LateWeave` 意图
- **THEN** 意图被拒绝且不创建 attempt；剩余 ≤ 1.0s（`(2.5 − 0.5)/2`）时同一规则重新提交成功
