# 设计：带增伤的总威力指标、队伍窗随起手、团辅落点、DoT 快照判据

## 1. 指标：一条口径，三个来源

### 1.1 定义

```
WeightedPotency = Σ_每次伤害结算 ( 本次威力 × 本次增伤倍率 )
ObjectiveValue   = WeightedPotency / max(1, ActiveMs) × 120_000
```

- 「本次增伤倍率」在直伤处是 `DamageMultiplierFor(target)` 的当帧值，在 DoT 跳处是该条 DoT 的 `SnapshotMultiplier`（施加那一刻锁的值）。两者本来就是同一个函数的结果（`test/AEAssist4.Simulation/SimulatedCombatWorld.Damage.cs:163-174`，支援窗 +15% 只在末行乘一次）。
- **不含**信念、暴击/直击（实际或期望）、DoT 速度：这些是面板属性与确定性节拍，不是策略选择。它们留在账上只作诊断（`TotalAdjustedPotency` / `TotalExpectedDamage` 保留字段，不进评分、不进报告主行）。

### 1.2 落点

唯一结算函数是 `DealDamage`（`test/AEAssist4.Simulation/SimulatedCombatWorld.Damage.cs:297-387`），直伤（`test/AEAssist4.Simulation/SimulatedCombatWorld.Action.cs:315-317`）、AoE 溅射（`test/AEAssist4.Simulation/SimulatedCombatWorld.Damage.cs:394-405`）、DoT 跳（`test/AEAssist4.Simulation/SimulatedCombatWorld.Events.cs:307-336`，mul 取 `runtime.SnapshotMultiplier`）三条路都走它。因此在它内部加一处累加即可覆盖全部：

```csharp
TotalWeightedPotency += potency * multiplier;   // 与 351 行 TotalPotency += potency 并列
```

`ResetDamage`（`test/AEAssist4.Simulation/SimulatedCombatWorld.Damage.cs:430-455`）同步清零。

### 1.3 读数替换

| 位置 | 现状 | 目标 |
|---|---|---|
| `acr/tools/AEAssist4.BardAI.Trainer/EpisodeResult.cs:200` | `TotalPotency / ActiveMs × 120_000` | `WeightedPotency / ActiveMs × 120_000` |
| 同上 `:243-244` Summary 主行 | `potency/adjusted/damage/expected/party/partyBuff` 并列 | 只留 `objective`、`potency`（=加权威力）、`direct`/`dot`（加权威力的分表）、`party`/`partyBuff`（队伍账，诊断） |
| `Episode/EpisodeSuite.cs:114` | 加权 `ObjectiveValue` | 不变（口径自动跟随） |
| `Episode/SuiteTailScore.cs:153` | `ObjectiveValue` | 不变 |
| `BardEpisodeRunner.cs:853-858` | 写 `TotalPotency`/`AdjustedPotency`/`ExpectedDamage` | `Potency` 写加权威力；其余字段保留但不再进 Summary 主行 |

### 1.5 研究侧必须换成同一货币

只要研究侧还读「伤害」，就又是两套尺子。因此：

- `Analysis/PriorityModel` 的 `TotalExpectedDamage` / `RemainingDotExpectedDamage` 换成加权威力（威力 × 倍率，去掉信念/暴击/直击/DoT 速度）；
- `Analysis/PriorityFidelity`（`:93-95`，容差 `PriorityFidelityComparison.cs:50` ≤1%）改成「模型加权威力 vs 世界加权威力」；
- `Scenario/ScenarioReading` 新增 `PolicyWeightedPotency`；`Analysis/PriorityTableSearch`（`:470`）的判据去掉 `--judge-damage` 分支，恒用加权威力；
- regret ledger / gene-miner / 配对报告的读数字段跟随（字段名可以保留，值换成加权威力，必须在注释里写明）。

### 1.4 契约文档

`test/AEAssist4.Simulation/SimulatedCombatWorld.Damage.cs:163` 的增伤入口注释与 `:52` 的账本注释都指向 `docs/contracts/objective-v3.md`；v2 文档保留原样（历史读数还在引用它）。

## 2. 队伍窗随起手长度移动

### 2.1 规则

起手 N 个 GCD（= `BardOpenerExpectation.TargetBurstGcd`）⇒ 两条窗口的周期内起点都是 `N × 2500ms`：

| N | 支援窗（玩家 ×1.15） | 队友爆发窗（DPS ×2） |
|---|---|---|
| 2 | `[5.0s, 25.0s)` | `[5.0s, 30.0s)` |
| 3 | `[7.5s, 27.5s)` | `[7.5s, 32.5s)` |
| 4 | `[10.0s, 35.0s)` | `[10.0s, 35.0s)` |

长度不变（`SupportDurationMs=20000`、`BurstDurationMs=25000`）。

### 2.2 两份常量必须同源

现在有**两份**硬编码 5000：

1. 策略侧 `acr/src/AEAssist.ACR.BardAI/Runtime/BardObservation.cs:32` `PartyBuffStartMs = 5_000`（`PartyBuffPhase` 在 `:703-711`），由 `BardObservationContractTests.cs:26-31` 钉等于 `SimulatedPartySpec.Default`；
2. 规划内核侧 `acr/src/AEAssist4.CombatRoutine.Ai/Planning/PlanPartyProfile.cs:27,30` `BaselineSupportStartMs/EndMs = 5_000/25_000`，被 `Bard/BardRewardModel.cs:294` 的 `PartyProfile.PlayerDamageFactorAt(...)` 消费（直伤估值乘不乘得到支援窗）。

改法：`BardPolicyOptions` 新增 `PartyWindowStartMs`（默认 5000，范围 0–30_000），经 `BardPolicy` → `BardObservation`（把常量改成实例字段）与 `PlanPartyProfile.Create(...)` 同时下发；训练器按 `TargetBurstGcd * 2500` 设它，世界侧用 `PartyPhaseShift` 同一份数平移 `SupportStartMs` 与 `BurstStartMs`。约定测试改成「三者相等」而不是「都等于 5000」。

## 3. 团辅落点：只声明位置

### 3.1 现状

- 「第 3 个 GCD 开双团辅」只活在离线序列 `Bard/BardOpeners.cs:126-139`（`SequenceStep` 线性表）与 `Bard/BardOpenerExpectation.cs:23-29`（key → 拍数）；生产装配不声明 plan（`BardAiRotationEntry.cs:89-113` 没有 `.Plans(...)`）。
- 生产真正决定团辅落点的是排班表 `Policy/SchedulePlan.cs:51-57` 的四个 `BurstHeadStep`，`GcdOffset` 相对**爆发窗头锚点**；锚点 = 歌轴起点（放浪神落地那一 GCD，`Policy/BardScheduler.cs:184` 的 `_cycleAnchorMs = now` + `RestartBurst`）。所以猛者固定落在 1.55 秒。
- 同槽内顺序由列表次序决定（`BardScheduler.cs:544` 的 `for` + `:560-561` 首个到期即交），唯一保序规则是「光辉等猛者」（`:570-577`）。`BurstHeadStep` 没有优先级字段（`SchedulePlan.cs:146`）。

### 3.2 改法

1. **锚点改成开打第一拍**：`BardScheduler.RestartBurst` 的锚点取 `BardSessionMemory.OpenerBaseCycle` 对应的槽起点（而不是当前 `now`），于是 `GcdOffset` 的语义变成「开打后第 k 拍」，与「第 3 个 GCD」直接对应；120 秒周期由 `anchor0 + 120k` 复现（无时间轴时），有时间轴时仍以窗上升沿重锚。
2. **默认槽位改成第 `N-1`、`N` 两拍的 4 个织入槽**：`BardResolver.MaxWeavesPerCycle = 2`，一个 GCD 只装得下 2 发 oGCD，所以「第 3 个 GCD 附近的两块窗口」= GCD3 与 GCD4 各自的织入窗口，共 4 槽。`SchedulePlan.Default.BurstHead` 从 `101@0 / 118@1 / 25785@1 / 107@2` 改成三件团辅占 `N-1`、`N` 两拍（谁在哪一拍由估值定）、纷乱箭在 `N`。若四槽装不下（药水 + 三 buff + 纷乱箭 = 5 件），必须报「溢出」读数，不许静默顺延到下一拍。
3. **同槽内顺序由估值决定**：`TryDueBurst` 在同槽多件到期时，不再按列表次序取第一件，而是把同槽候选交给候选估值（`BardExpectedGain.Of`）取最大者；唯一的硬约束保留「光辉不得早于猛者」（`IsRadiantFinaleGatedByRagingStrikes`）。这是 `BardScheduler` 与 `BardScheduleArbiter` 的消费端改动，`SchedulePlan` 数据形状不变。
4. **训练器与生产同源（目标；P3.5 未交付）**：计划让 `--opener=3g100` 只影响 `TargetBurstGcd` 与队伍窗起点、不再装配 45 秒的固定序列 plan；现状是 `--opener=<key>` 仍装配固定序列（生产装配不声明 plan，`3g100` 实测 selection 比默认低 287.89，已归档为负结果）。`EpisodeOptions.OpenerPlanKey` 只用于离线对照。

**补一句实话（P3 实现时定的）**：这四件都是 0 伤害的 oGCD，所以第 3 条的「同槽顺序由估值定」在 P3 是**退化的**——`BardExpectedGain.Of` 对 0 威力动作给出的增量全是 0，同槽先后实际仍由 `BurstHead` 的列表下标决定（`TryDueBurst` 按列表 for、首个到期即交）。这不是没做完：同槽两件只差一个 600 ms 织入槽、窗长 20 秒，先后对窗内覆盖没有实质影响；真正的硬约束只有第 3 条最后那半句「光辉不得早于猛者」。要给这四件排出真正的次序，得先有「这 60 ms 差多少」的量，那是 P4/P5 的事，不是调一下 `SchedulePlan` 能解决的。

### 3.3 验收读数

生产语义的 trace（`--opener=none`）里，第一圈团辅落地时刻应为 `(N-1) × 2500 + 开打偏移` 且三件同拍；`recastMargin`/`songLapse` 不退化。

**这个模型的量程上限要记住**：世界只让队伍支援窗乘**玩家自己的伤害**，20 秒窗 ×15% 摊在 150 秒场上，窗位置整体平移 ±2000 ms 的全部可动幅度只有 ±90 点头（实测 phase 的 party 轴 68/20 点、lindwurm 85 点），真实的 2 分钟队伍窗是多职业叠加、被这个模型**低估**了；P3 的 A/B/C 因此用「三件 buff 与窗的交叠秒数」选优（96.5s / 85.8s / 94.7s），objective 只用来确认没有别的退化。

## 3.5 切歌前兑现 PP（独立阶段，可与 P1 并行）

### 3.5.1 复现

实机 `Log-2026112212.log`：42.93 秒诗心 rep 0→1（`songRemain=2952`）→ 43.43 秒 GCD refulgent（此刻 rep=1、remain 2453，唯一可织入的 GCD）→ 44.10 秒 mages-ballad 强交（remain 2373）→ 44.17 秒 rep=0。那一层被切歌吃掉。

三层原因：① 歌轴按设计提前切（`BardSongCycle` WM 段 43000 + `BardScheduler` `CutLeadMs=2000` + `SongCutWeaveLeadMs=800` ⇒ `remain ≤ 2800` 到期）；② 43.43 那发 GCD 的动画锁 592ms，可用织入窗只剩约 80ms；③ oGCD 车道顺序是「药水 → `BardScheduleArbiter.TryForce` 强交 → 候选估值 → 贪心」，歌切一到点就强交，PP 没有比较机会。

估值侧其实记了这笔账：`Valuation/BardSongValue.cs:146-199` 的 `SwitchStockDelta` 里有 `value -= BardDamageModel.PitchPerfectPotency(repertoire)`，但强交不走估值。

### 3.5.2 改法

在强交歌切之前插一道**依赖序**（不是估值、不是新参数）：若 `repertoire ≥ 1` 且 PP 可用且本槽仍有织入容量，则本槽先交 PP、歌切留到下一槽。

边界：槽满、PP 不可用、目标不可选中 → 照常切歌；歌切最多被推迟 1 个织入槽，**任何情况下不得把切换推迟过复唱边界**（不许新造 `songLapse`，`noteSkipped` 不许增加）。

## 4. 窗尾刷 DoT：快照收益判据

### 4.1 已有机制

- 每条 DoT 的快照倍率在策略侧**可读**：`PlanStatusSlot.DotSnapshot.DamageMultiplierMilli`（`PlanDotSnapshot`），由 `BardStateProjector.LockDotSnapshot`（`BardStateProjector.cs:1121`）从 `BardSessionMemory` 的 `_causticSnapshotMultiplier/_stormSnapshotMultiplier`（`BardSessionMemory.cs:176-194`）写进来；剩余时长的读法在 `Bard/BardDotRefreshGate.cs:42`（`DotRemaining`），uptime 地板常量在同文件 `:29`（`RefreshDeadlineMs = 3_000`）。
- 收益算术已在 `Decision/BardExpectedGain.cs`：`RefreshSlotGain`（`:176`）、`DotDelta`（`:306`）、`ExpiryCost`（`:367`）。
- 现成的排班项 `Policy/SchedulePlan.cs:185` `WindowTailDotStep(uint ActionId, long TailLeadMs, long RefreshWithinMs)`，默认 `null`（`SchedulePlan.cs:64`），机制在 `BardScheduler.TryDueWindowTail`。

### 4.2 判据

把「窗尾强制刷」换成「快照差驱动的刷新」：

```
RefreshSlotGain = Σ_剩余跳 tick威力 × (m_new − m_old)
                + Σ_延长跳 tick威力 × (m_new − m_旧到期时倍率)
                + 直伤 − 填充机会成本
refresh 当且仅当  RefreshSlotGain > 0（地板 ≤ 3 000 ms 仍由安全层无条件续期）
```

**实现（P4 实际落地的形态）**：判据本体只有一处，`Decision/BardExpectedGain.cs:176` 的 `RefreshSlotGain(state, previous, next, effectiveAtMs, lifeEndMs, partyProfile)`；`m_old`/`m_new` 直接取 `previous`/`next` 的 `DotSnapshot.DamageMultiplierMilli`（与内核 `ApplyStatuses` 真会锁进去的值同源），跳数用 `BardRewardModel.CountTicksOver` 在剩余时长上数 3 秒跳，不拿 45 秒满跳代用。`BardDotRefreshGate` 只留 uptime 地板（`RefreshDeadlineMs` / `DotRemaining`），不再有第二份判据。

**没有**新增 `SnapshotDriven` 开关、**没有**给 `WindowTailDotStep` 加字段、**没有**改 `BardScheduler`：排班面保持 `WindowTailDot = null`，判据是纯估值，不靠「窗尾」这个位置。这与 §4.3 的结论一致——T4.3 的错不在「窗尾刷」，在「无条件刷」。

### 4.3 与旧否证的关系

上一轮 T4.3 的否证前提是「窗头已有一发 IJ 锁进 1.54、窗尾再刷会覆盖」；本判据下该前提自动不成立（`m_new` 低于旧快照时 `RefreshSlotGain < 0` 就不刷）。P4 已按新判据重判：**判据采纳**（free 轴 `1.00` 桶 48.4 % → 27.6 %、`≥1.15` 桶 4.2 % → 43.7 %，实测落在 `1.48`），排班项 `WindowTailDot` 仍保持 `null`；`selection` −0.27 % 的机制是两条 DoT 相位被拆开，归基因组 `dotPolicy` 的 `re-pair` 项去搜，不用手工相位同步项补（见 `acr/docs/ai-acr/negative-results.md`「窗尾刷快照判据」与「两条 DoT 相位拆开」两节）。

## 5. 阶段与依赖

- P1（指标）是无依赖的地基：P3 第一圈相位与 P4 的判据都读它；研究侧货币（§1.5）与 P1 同一阶段收尾。
- P2（切歌前兑现 PP）只改 oGCD 车道的依赖序，与 P1 文件不相交，可并行；它与 P3/P4 都改 `BardScheduler` 邻近区域，所以 P3/P4 必须排在它之后。
- P3（队伍窗 + 团辅落点）改「第一圈相位」：起手 N 决定窗起点，窗起点决定团辅是早是晚，两者必须一起回归。
- P4 依赖 P1（否则快照收益在评分里看不见）。
- 执行顺序：**P1 ∥ P2 → P3 → P4 → P5（重判与实机复核）**。

## 6. 风险

- **基线全废**：`selection 22686.29`、`phase 24826.27`、trace SHA `0DF45E6E…492B12`、`priority-model D84014FE…60CC5` 全部失效，必须在 P1 里一次性重出并写进 tasks 的「收官读数」。
- 加权威力会让 DoT 快照/队伍窗/药水相对变贵，历史最优排班（43/43/34 歌轴、猛者@0）可能不再最优——这是预期结果，不是回归。
- P3 的「同槽顺序由估值定」会改变 oGCD 提交顺序，`WORLD` 行的动作序可能变化，依赖 git 历史读数的文档要同步。
