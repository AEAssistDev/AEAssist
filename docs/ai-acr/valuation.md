> 回答什么问题 / 读者 / 不回答什么：回答伤害、DoT、战歌、爆发窗与终端价值各自怎么折成同一个数、单位是什么、代码承认哪些边界；读者是改估值或核对读数的人；不回答判据归哪层（见 [decision-path.md](decision-path.md)）与参数现值（见 [tuning.md](tuning.md)）。

> 代码行号锚定 2026-10-25 的 A8/B 收口（本轮重钉）。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 目标态：Learned 已删除（A8b-4）、PlanLayer 已移入 `Experimental`（A8b-3）。本文只写估值公式与边界，不写 388 维布局、不写已删类型。

# 单位

所有估值折成**伤害单位**：`威力 × 增伤倍率`，不含信念 / 暴击 / 直击。同状态下那三样对所有动作是公共因子，比值里约掉（`BardDamageModel.cs:123`）。DoT 跳伤、直伤、团辅队伍增量都换算到这一个尺度后才能互相比较。

# 玩家侧倍率 M

```text
M = 猛者(1.15) × 光明神(1 + 0.02 × 尾声种类数) × 队伍支援窗(1.15) × 爆发药(1.10)
M = clamp(M, 1, 2)
```

- 实现：`BardDamageModel.CurrentMultiplier`（`BardDamageModel.cs:105-119`）；四个常数在 `:22`、`:25`、`:29`、`:34`。
- 光明神层数为 0 时不乘（读不全按「没有」处理，`:117-119`）。
- 爆发药只在读到状态时乘；读不到按 1.0，不猜（`BardState.HasPotionBuff`）。

# 单发伤害与目标口径

| 量 | 公式 | 出处 |
|---|---|---|
| 单发伤害 `ExpectedDamage` | 28 条动作的 `switch`，按动作类型分三类（见下） | `BardDamageModel.cs:164-254` |
| 目标口径 `ObjectiveDamage` | `ExpectedDamage × (团辅动作 ? 1 + θ : 1)` | `BardDamageModel.cs:92-96`、`:98-99` |
| 团辅动作名单 | 战斗之声、光明神、三首歌 | `BardDamageModel.cs:79-81` |
| θ | 队伍增量权重，现值见 [tuning.md](tuning.md) | `BardTuning.PartyBuffWeight`（先验 2.0，按参数传入） |
| 窗内增量时间表 | 20 秒窗、2 500 ms GCD、每 GCD 220 威力 | `BardWindowSchedule.DefaultWindowMs/DefaultGcdMs/DefaultPotencyPerGcd` |

`ExpectedDamage` 的三类：

1. **直伤**：`威力 × M`（如爆发射击 220、辉煌箭 280；`BardDamageModel.cs:180-183`）。
2. **三条 DoT**：`M × 等价威力`，跳数部分带反事实基线 `−(15 − n)`（`:184-204`）。
3. **爆发开关**：按「这一发开启的窗内增量」计价，只对「窗内打满爆发射击」这条排程臂成立（`:219-237`）。

# DoT

```text
ΔDoT = Σ_在场 DoT  单跳威力 × [15·M − n·M_old − (15 − n)] / M
```

- 口径与推导：`BardDotValuation` 的类型注释（`DeltaDoT` 段）。
- 常量：一跳 3 000 ms、一条 45 000 ms = 15 跳；单跳威力烈毒 20、狂风 25；本体威力伶牙俐齿 100、烈毒 150、狂风 100（`BardDotValuation.DotTickMs/DotDurationMs/DotFullTicks/CausticTickPotency/StormTickPotency/IronJawsBasePotency`、`BardDamageModel.cs:63-66`）。
- `n` 的取法：剩余毫秒按 3 秒**向上取整**，夹到 0..15（`BardDotValuation.TicksLeft`）。
- 倍率比判定：`BardDotValuation.ShouldRefresh` 用 `M / M_old > R`，R 由 `BardSequenceSearch.IronJawsDue` 从 `BardTuning.DotRefreshRatio` 传入（先验 1.216，见 [tuning.md](tuning.md)）；推导是 `675 / 555`（`BardDotValuation.RefreshRatioThreshold` 的注释）。
- 目标寿命剪枝：`maxTicks = min(15, floor(剩余寿命 / 3 000))`；证据不足时按 15（`BardSequenceValuation.cs:191-206`）。
- 边界：快照倍率由 `BardSessionMemory` 跨帧记录，从未观察到按 1.0（`BardState.CausticSnapshotMultiplier/StormSnapshotMultiplier`）。

**P2 起按固定终点截断**（2026-10-25）：终端存量只计**根帧时刻 + 一个 DoT 周期**（再被战斗结束夹住）之前、按整 3 000 ms 块算的跳数；刷新把 DoT 续到终点之后不再多拿。跳数是**下界**（真实相位最多让每条 DoT 少算一跳；按相位做实会让 `Selection` 从 29 614.02 掉到 29 523.43，已放弃）。"剩余 ≤ 8 秒"那条候选资格窗口随之退场（`IronJawsDue` 只保留倍率升级与安全冗余两条）。终点**不能**取搜索视界（~20 秒）：DoT 的 15 跳本来就在视界之外，按视界剪会把这一项归零。终点之外的状态只有 `TerminalStock` 记 0，叶子的 `Damage` 仍计到叶子时刻（短战斗最后几秒不硬截断）。叶子分没有第二项。实测读数见 [readings.md](readings.md) 的 B 阶段一节。

# 战歌覆盖

```text
CoverageValue(song, ms) = GcdSlots(ms) × 220 × M × (1 + gain(song))
CoveragePerSecond(song) = 220 × 1000 / 2500 × M × (1 + gain(song))
SwitchValue(target)     = CoverageValue(target, 45s) − CoverageValue(current, 剩余) − 45s 的基准
```

- 实现：`BardSongCoverage.CoverageValue/CoveragePerSecond/SwitchValue`。
- 歌时长 45 秒 = 18 个 GCD（`BardSongCoverage.SongDurationMs`）。
- 三首歌的相对增益只有状态表那三条：贤者 +1 %、放浪神 +0.784 %、军神 +0.75 %（`BardSongCoverage.RelativeGain` 的注释与分支）。
- 切歌时刻 **43 / 43 / 34 秒**（120 秒周期）：`BardSongSchedule.WanderersCutMs/MagesCutMs/ArmysCutMs`。
- 提前量 = 45 秒 − 目标时长：放浪神 / 贤者 2 秒，军神 11 秒（`BardSongSchedule.CutLeadMs`）。
- 固定循环：放浪神 → 贤者 → 军神 → 放浪神（`BardSongSchedule.Next`）。
- 目标态（R10）：歌轴改计算式，按覆盖收益比较「继续唱 vs 现在切」；上面那张固定表只作保底（方案 §4.2-R10、§4.4）。
- 边界：军神的诗心 4 %/层 GCD 加速在本通道里不建模，GCD 只有 2 500 ms 一档（`BardSongCoverage` 的「军神的诗心加速不建模」段）。
- 边界：`BardSongSchedule.ArmysCutMs` 上方的行内注释写「43 + 42 + 35」，与三个常量不一致；以常量与 `CutLeadMs` 为准。

# 爆发窗

```text
候选 t_w ∈ {now, now+2.5s, …, now+30s}
score(t_w) = Σ_{t ∈ [t_w, t_w+20s), 每 2.5s 一格}  M_self × (1 + θ × partyPeak(t))
             − delayMs / 20 000 × 1.15
partyPeak(t) = 1 当 t % 120s ∈ [5s, 30s)，否则 0
选择：bestScore > nowScore × (1 + D) ? best : now
```

- 实现：`BardWindowPlanner.WindowScore/ChooseWindowStart`。
- `M_self = 猛者 1.15 × (1 + 0.02 × 尾声数)`（`BardWindowPlanner.SelfMultiplier`）。
- 死区 D 与门提前量是收益参数的两维（`BardTuning.WindowDeadZone` / `WindowGateLeadMs`，先验 0.04 / 250，见 [tuning.md](tuning.md)）；`ChooseWindowStart` 的 `<remarks>` 写了死区的理由。
- 不可选中格记 0；`FightEndMs` 已知且装不下整窗时整窗记 0（`BardWindowPlanner.WindowScore`）。
- 边界：`BardWindowPlanner.Allows` **只判下界**（`now ≥ t_w − WindowGateLeadMs`）；上界不做——迟滞在 `BardDecisionLoop.EnsureWindowStart`，再加一条上界会把"窗内第二件开关"挡掉。旧的未接线常量 `GateTailMs` 已删（R11 的"要么接上、要么删"选了"删"）。
- 边界：`ChooseWindowStart` 里旧的 `_ = DeadZone;` 空操作随常量删除一并消失。

# 终端价值

叶子分（`BardSequenceValuation.LeafScore`）：

```text
LeafScore = Damage + TerminalStock(截止到"根帧 + 45 s"的 DoT 跳 × 各自快照倍率)
```

- `TerminalStock` 只算 DoT，不算资源 / proc / 复唱（`BardSequenceValuation.TerminalStock`）；三种解析式口径都比只算 DoT 差，读数见 [negative-results.md](negative-results.md)「解析式终端价值」。
- 估值终点 = 根帧 + 一个 DoT 周期，再被 `FightEndMs` 夹住（P2）；`long.MaxValue` = 不截断。

## 学习版终端价值 V（已删除，S3b）

- **已删除（2026-10-26，S3b）**：`BardTerminalValue`（15 维岭回归 + `Evaluate` + `BardRolloutProbe` 委托）、`BardTerminalValueMode`、叶子分里的 `V(leaf)` 一项，以及训练器 `fit-terminal-value` / `TerminalValueSamples` / `TerminalValueFit` / `--terminal-value` / `--lambda`。发布包里搜不到这些符号。
- **读数**（本机 `b5` 构建，`eval --suite=selection --allow-research`）：关（默认）`aggregate objective=29614.02`、`lindwurm dot=98.7 %`、`potency=76175`；开（`--terminal-value=auto`）`aggregate objective=28723.04`（**−3.01 %**）、`lindwurm dot=90.6 %`、`potency=66750`（**−12.4 %**）。
- **门**：≥ +0.3 % 且 `dotUptime ≥ 95 %` 才保留；两项都不达标 ⇒ 删。假设 / 结论 / 出处见 [negative-results.md](negative-results.md) §11；历史读数与拟合细节在 `docs/archive/plans/2026-10-24-model-first-refactor.md` §17。

# 代码承认的近似

| 近似 | 出处 |
|---|---|
| rollout 的 proc 只有 bool，计时按满时长起步 | `BardRollout` 的类型注释 |
| 九天连箭的 +1 诗心不建模；诗心只从 DoT 跳来 | `BardRollout` 的类型注释 |
| `BardRollout.Damage` 不含歌 / buff 对直伤的倍率，倍率经 `ToState` 交给调用方 | `BardRollout` 的类型注释 |
| DoT 跳相位按 `(ElapsedMs + NowMs) % 3000` 近似 | `BardRollout.MsToNextDotTick` |
| 军神的诗心 GCD 加速不建模 | `BardSongCoverage` 的类型注释、`BardRollout` 的 `ArmysPaeon` 段 |
| 五个防御动作的伤害恒 0 | `BardDamageModel.cs:252-253` |
