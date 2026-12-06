# 规划内核契约（planner v1）

本契约规定模型驱动规划内核的机读语义，约束 `acr/src/AEAssist.ACR.BardAI/Planning/`（命名空间 `AEAssist4.CombatRoutine.Ai.Planning`）、诗人机制实现 `acr/src/AEAssist.ACR.BardAI/Bard/`，以及离线搜索与重放扩展 `acr/tools/AEAssist4.BardAI.Research/Planning/`。职业事实表出处见 [brd-facts-v1.md](../../acr/docs/contracts/brd-facts-v1.md)。

## 落点与边界

- **规划内核**：位于 `acr/src/AEAssist.ACR.BardAI/Planning/`，随 `AEAssist.ACR.BardAI` 单包编译发布，宿主工程不引用它；职业机制扩展位于 `acr/src/AEAssist.ACR.BardAI/Bard/`（命名空间 `AEAssist.ACR.BardAI.Bard`）。
- **研究搜索与重放**：`PlanDeadlineSearch`、`PlanFeasibility`、`PlanSearchTruncation`、`PlanInfeasibilityKind`、`PlanIndependentReplay`、`PlannerArtifactHeader` 等离线搜索与重放类型位于 `acr/tools/AEAssist4.BardAI.Research/Planning/`。
- **职业事实归属**：`BardJobFacts` 与 `Generated/Facts.g.cs` 位于职业包 `acr/src/AEAssist4.JobPack.Bard/`。
- **与宿主的边界**：规划器不直接提交动作、不读游戏内存、不读文件、不读墙钟；只消费帧快照、约束快照、时间轴快照与编译期常量，动作出口仅经 ACR 返回的 `ActionIntent` 交由宿主 `CombatScheduler` 提交。执行反馈在包内经下一帧 `ExecutionHistory`、`CombatEventBatch` 与 `OnExecutionEvent` 事后可见。

## 时间与时钟

- **单位与时基**：统一使用毫秒 `long`（字段名带 `Ms`），以战斗开始为 `0`（锚定 `EncounterSnapshot.CombatElapsedMs`）。内核不读墙钟、`DateTime` 或内置计时器；`Advance` 仅接受严格向前推进。
- **三时刻分离**：
  - `SubmittedAtMs`：宿主接受提交的时刻；
  - `EffectiveAtMs`：动作实际生效（伤害结算 / 状态施加 / 效果覆盖）的时刻；
  - `ObservedConfirmedAtMs`：本地观测到确认的时刻。
  机制约束落在 `EffectiveAtMs`；确认晚到不得判机制失败，也不得触发重复补招。
- **同刻事件全序**：同一毫秒内按 `(到期时刻, 事件种类序, 来源序号)` 结算，种类序由 `PlanEventOrder.KindsInOrder` 固定。两发 oGCD 按各自生效时刻推进，不视为同刻生效。
- **GCD 时长**：由当前状态与机制决定，不写死为 2500 ms。

## 动作、等待与转移

- **动作与目标**：`PlanActionKind` 含 `Gcd`、`Ogcd`、`Item`、`Potion`、`Wait`（等待为一等动作）；`PlanAction(ActionId, Kind, Target)`；`PlanTarget` 区分 `Self`、`Enemy`、`Ground`。敌方目标使用生命周期身份 `PlanTargetId`，`ObjectId` 复用给新敌人时旧 DoT 快照与义务同步作废。等待仅在有意义事件边界生成，不做毫秒级穷举。
- **纯函数转移核（`IPlanningKernel`）**：所有方法为纯函数，无隐藏可变状态。统一转移入口：
  - `ApplyAction(in PlannerState, in PlanAction, in PlanRandomOutcome, IPlanEventSink?)`
  - `AdvanceTo(in PlannerState, long toMs, in PlanRandomOutcome, IPlanEventSink?)`
  二者共用返回值 `PlanTransitionResult`（下一状态、生效时刻、收益、待裁决 `PlanRandomRequest`、有效性/原因）。
- **时间推进计收益**：`AdvanceTo` 必须逐段经 `AdvanceToNextEvent` 推进，每段按同一 `RewardOfTransition` 结算后累加，避免跳过中间事件或让等待变成零成本。
- **非法分支不抛异常**：不成立的转移返回 `PlanTransitionResult.Invalid`（`IsValid == false`、`Reward == NaN`、`EffectiveAtMs == PlannerClock.UnknownMs`、`NextState` 保持入口状态、附可机读 `Reason`），不以异常控流。
- **事件与收益同源**：DoT 跳伤时刻由单一算术源（`BardRewardModel.TryResolveTickWindow` / `TickAtMs`）同时服务事件与收益。事件按世代号与序号（`PlanStateEvent.SameIdentityAs`）标识，禁止按内容去重。不传 `IPlanEventSink` 时结算状态与收益完全一致；有界收集器满时置 `Overflowed` 停收。
- **随机判定协议**：一次转移最多登记一个 `PlanRandomRequest`（语义键 `(接缝, 绝对时刻, 同刻序号)` + 分布），未给 `PlanRandomOutcome` 时返回 `PlanTransitionResult.Pending`（与 `Invalid` 严格分离，不提交半条转移）。`PlanRandomPolicy` 区分 `Explicit`（仅用显式 outcome）与 `Quadrature`（确定性低差异求积 `floor(n·p) > floor((n-1)·p)`，仅用于规划期望估值，不作世界证据）。`PlanRandomSampler` 与模拟世界 `SimulatedProcSampler` 逐键同构。

## 状态

`PlannerState` 是内核唯一可变状态结构，必须支持纯值复制且复制零堆分配。

### 必备状态组

| 分组 | 内容 |
|---|---|
| 自身 | 实际 GCD 剩余与时长、各复唱组/充能（层数、单次、剩余、下一层）、资源与量谱、连击与剩余时间、施法（动作、剩余、可打断性）、动画锁 |
| 状态 | 自身 buff/proc 剩余毫秒、层数、来源、可驱散性；DoT 剩余与施加时刻锁定的快照倍率/发动率 |
| 执行 | 在途动作（已提交未生效、已生效未确认）、队列、上次确认序号 |
| 生存 | HP、MP、护盾、减伤、免疫 |
| 敌人 | 生命周期身份 `PlanTargetId`、HP、可攻击性、距离/范围事实、状态、自身 DoT 快照 |
| 环境 | 阶段、未来可攻击区间、已知伤害/击退事件、战斗终点估计、固定团队模板相位 |
| 版本 | `PlanStateVersions` 四元组：状态版本、约束版本、环境版本、模型版本 |
| 爆发窗 | `BurstWindowKnown`、`InBurstWindow`、`NextBurstInMs`、`BurstCycleMs` |

### 爆发窗三态与来源置信度

- `NextBurstInMs`（毫秒 `long`，半开窗 `[StartMs, EndMs)`）：`0` 表示已声明且当前在 `Allowed` 窗内；`> 0` 表示窗外距下一个 `Allowed` 窗起点的毫秒数；`-1` 表示不可知（`BurstWindowKnown == false` 或无后续 `Allowed` 窗，`Forbidden` 窗不参与等待）。消费前必须先检查 `BurstWindowKnown`；`BurstWindowKnown == true` 时参与 `ValueEquals` 与 `ComputeCheapKey`。
- 字段来源与置信度：`PlanFactOrigin`（`Observed` / `Applied` / `Inferred`）与 `PlanFactConfidence`（`Unknown` 为一等值，禁止用 `0` 或乐观满时长冒充未知）。

### 版本四元组（`PlanStateVersions`）

缓存键包含状态、约束、环境、模型四个分量；全 0（`PlanStateVersions.Initial`）表示求解器未声明版本（视为未知，不得当成“未变化”）：

- **约束版本**：直接由 `IPlanningKernel.Constraints` 的 `(Epoch, Version)` 导出；
- **模型版本**：由 `IPlanningKernel.ModelHash`（诗人侧为 `BardModelHash.Compute`，覆盖动作表、量谱参数与 `PlanEventOrder`）折入；
- **环境版本**：无状态 `EnvironmentHash` 仅折构造期常量，带状态 `EnvironmentHashAt(state)` 折入时间轴、敌人集合/可打性/无敌与阶段，排除 `NowMs`（进度）与 `CombatEndMs`（避免重复折叠并由方案 `HorizonMs` 单独承载）。

## 约束/许可/义务

```text
PlanConstraintSet { Epoch, Version, Constraints[] }
PlanConstraint    { Kind, Hardness, Ownership, Subject, StartMs, EndMs, HasKnownEnd, Source, Version }
```

### 约束种类（`PlanConstraintKind`）

| 种类 | 语义 |
|---|---|
| `ActionBan` | 指定动作（`Subject` = 动作 ID）在窗口内禁止发起 |
| `CategoryBan` | 指定动作类别（`Subject` = `PlanActionKind`）在窗口内禁止发起 |
| `WindowBan` | 窗口内禁止发起动作（GCD/oGCD/道具/药水），**不禁止等待** |
| `TargetBan` | 指定目标（按生命周期序号）在窗口内禁止选中 |
| `ActionObligation` | 指定目标上的指定动作须在窗口内生效 |
| `EffectObligation` | 指定事件或窗口内目标效果必须有效（如防击退、减伤、护盾、血线） |
| `TriggerRequirement` | 血量等条件触发指定动作 |
| `RiskBudget` | 已知伤害后的存活余量与声明的不确定性包络 |
| `ActionLock` | 行动锁：窗口内连等待亦禁止，仅可由 `AdvanceToNextEvent` 推进越过 |
| `TargetObligation` | 敌对目标面义务：窗口内至少 `N` 次效果落在敌对目标上（`Subject` = `N`，非动作 ID） |

### 关键语义不变量

- **`WindowBan` vs `ActionLock`**：等待合法性按整段区间 `(NowMs, WaitUntilMs]` 判定，不允许发起跨过 `ActionLock` 的等待。越过 `ActionLock` 的推进步骤与动作步骤在类型上区分：动作步均须通过 `IsLegal`，推进步须可由前状态经 `AdvanceToNextEvent` 复现。
- **未知解禁两态**：`HasKnownEnd == false` 表示结束时刻未知，与“无锁”严格区分。任意未知解禁的硬 `ActionLock` 与 `[起点, 视界]` 相交时，先于搜索报风险，不得猜测解禁时刻。
- **`TargetObligation`**：判据为是否命中真实敌对目标身份（`PlanTargetId.None` 表示无敌方身份，不满足）；`Progress >= RequiredCount` 即满足且不再累加，错过不复活；进度进入 `ValueEquals` / `ComputeCheapKey`；冲突检测不得把次数 `Subject` 与动作 ID 混比。
- **硬度与归属**：`PlanHardness { Hard, Soft }`——硬约束进合法域不参与加权，软约束仅影响排序。`PlanConstraintOwnership { Automatic, PlayerHeld, ExternalHeld }`——非 `Automatic` 动作不得自发选择，但参与可行性判断。
- **版本与冲突**：`Epoch` 为会话级批次号，`Version` 为内容变更序号，缓存键同时包含二者。硬约束冲突不得静默放宽；冲突输出超容时须显式标记截断。全动作被禁时允许等待，无保底技能豁免。

## 结果三态与搜索完备性

离线搜索与读数层（`acr/tools/AEAssist4.BardAI.Research/Planning/`）以正交字段区分可行性、截断与停止原因：

- **`PlanFeasibility`**：
  - `Feasible`：在完整合法域内找到通过复检的可行方案；
  - `ProvenInfeasible`：合法域收全且已证明无解（附 `PlanInfeasibilityKind`：`ConstraintConflict` / `ObligationUnreachable` / `TargetUnavailable` / `DomainExhaustive`）；
  - `Unknown`：预算耗尽、域截断或存在未知解禁硬约束（`UnknownReleaseBlocksDomain`），**不代表无解**。启发式或受限搜索失败严禁标为 `ProvenInfeasible`。
- **`PlanSearchTruncation`（位标志）**：`None` / `Candidates`（候选表溢出）/ `Depth`（步数上限）/ `Information`（收益或估值读出 `NaN`）。仅当 `StopReason` 完备且 `TruncatedDimensions == None` 时搜索才算完备。
- **分数分离**：可重放累计分 `Score`（由 `PlanIndependentReplay` 精确复现）与含叶值估值的比较分 `EstimatedTotal` 分开存储。

## 收益与标签

四个收益量严格分字段，统一使用真实收益浮点单位（非毫秒、非时刻），不得互相顶替：

| 字段 | 定义 | 方向 |
|---|---|---|
| `CumulativeReward` | 搜索起点至当前已发生的真实累计收益（不含估值） | 向后 |
| `HorizonScore` | 搜索区间剩余部分的收益 | 向后 |
| `TerminalValue` | `V(末端状态, 剩余环境与契约)`：视界截断补偿 | 向前 |
| `ReturnToGo` | 从被标注状态到战斗与契约结束的期望收益（训练标签） | 向前 |

```text
Score = CumulativeReward + HorizonScore + TerminalValue
```

### 一致性与拆账规则

- **定义边界**：`TerminalValue` 与 `ReturnToGo` 是同一函数分别作用于视界末端状态与被标注状态；`Score` 只加 `TerminalValue`，绝不叠加 `ReturnToGo`；搜索必须最大化 `Score`。
- **标签自洽性（双检）**：对合法域内状态须同时满足 Bellman 方程 `ReturnToGo(s) = max_a [r(s,a) + ReturnToGo(s')]`（锁定绝对水平）与最优轨迹单步差 `ReturnToGo(s) − ReturnToGo(s') = r`（锁定斜率）。算不出精确期望时返回 `NaN`，不得用简化替代量或 `0` 顶替（`0` 仅表示确无后续收益）。
- **三段拆账（`PlanRewardSplit`）**：单次转移收益拆为 `Direct`（扣团队窗后的直伤）+ `Dot`（已挂 DoT 跳伤快照值）+ `Party`（团队支援窗直伤增量），`Total == TransitionReward`；任一段不可读时三段同时为 `NaN`（`PlanRewardSplit.Unreadable`）。
- **截断不冒充终局**：停止原因独立于置信度记录，区分真实终局（战斗结束、死亡）与截断（视界到达、上限剪枝、预算耗尽、信息缺口）；真终局末端补偿必为 `0`，截断状态须如实标注。
- **硬合法性独立**：硬约束由 `PlanConstraintSet` 与内核 `IsLegal` 保证，不由价值函数替代；完整 `V` 已含存量后果，不重复叠加同存量价格。

## 随机信息边界与固定团队模板

- **信息边界**：随机 proc 使用机制概率；固定 seed 仅用于复现，禁止预知未观测结果的规划；候选比较采用配对随机场景；教师与学生保持相同信息条件。
- **固定团队模板（`PlanPartyProfile`）**：作为带 `Version` 与 SHA-256 `Hash`（`ValidateHash` 强校验）的输入数据传入，不硬编码进内核。冻结基线 `PlanPartyProfile.Baseline`：120 s 周期、支援窗 `[5 s, 25 s)` 玩家伤害 `×1.15`、团队 DPS = `3 × 210`。生存风险预算按声明不确定性包络计算。
