> 回答什么问题 / 读者 / 不回答什么：回答死亡 / 复活的状态机、恢复期先做什么、恢复门怎么判、现在读数是多少；读者是改恢复逻辑或验收恢复的人；不回答一般估值（见 [valuation.md](valuation.md)）与目标模型（见 [targets-and-timeline.md](targets-and-timeline.md)）。

> 代码行号锚定当前工作树。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 死亡 / 复活与恢复期读数归 `BardRecoveryController`；`BardBurstPhase` / `BardDeathSnapshot` 两个纯值类型记录死前相位与资源。它的唯一调用点是 `BardResolver.Refresh`；**恢复期的爆发开关从候选域里剔除**（`HeldBurstSwitch`），**排班强交（`BardScheduleArbiter.TryForce`）同样被它拦下**——`SchedulePlan` 排好的那一发在保持期不提交、留在队列里等解禁。

# 状态机

```text
活 → IsDead 边沿 → 记录死前快照（BardDeathSnapshot）→ 清空计划与搜索缓存
   → 死亡期：两条 lane 都不出手
   → 复活边沿 → 恢复期
        ① 歌：仍由候选域的歌估值决定；控制器只判"按循环被推迟"
        ② DoT：仍由净威力账决定；复活后 10 秒内不重上已在身上的那条
        ③ 两个焦点都齐 + 歌在唱（或按循环被推迟）→ 恢复完成
   → 正常循环
```

- 边沿识别与实现：`BardRecoveryController.UpdateDeathState`（`BardResolver.Refresh` 每帧调用）。
- 死前快照类型 `BardDeathSnapshot`，记录死亡时刻、相位、窗起点、歌、两条 DoT、资源、三件爆发 buff 剩余。
- 死亡帧的 buff / 量谱已被世界清空，相位分类必须读**上一帧还活着**的状态；没有上一帧（一进场就死）时按「爆发未交」处理（`BardRecoveryController.EnterDeath` 的注释）。
- 死亡期不出手：`BardResolver.ResolveGcd` / `ResolveOgcd` 在刷新后先判 `state.IsDead` 直接返回 `NoDecision`；测试 `ADeadPlayerNeverActs`（`BardResolverTests`）与 `NoActionIsSubmittedWhileDead`（`DeathRecoveryPolicyTests`）。
- 恢复期保持爆发开关：`BurstSwitchesHeld` 为真时，`ApplySafetyLayer` 把三件爆发开关从候选域里删掉并计 `RecoveryVetoes`——决策面只有一个出口，没有"拒了再换一发"的机会，所以必须是域过滤而不是事后拒绝。**裁剪只作用于候选，不作用于排班强交**，所以 `BardResolver` 在 `BardScheduleArbiter.TryForce` 成功之后再判一次 `HeldBurstSwitch`：命中就不提交、不记 `NoteSubmitted`，排班项留到解禁后的下一帧。两处共用同一个 `IsBurstSwitch` 名单，不另写一份"哪三件算爆发开关"。
- 恢复期**不自带选招**：控制器不产生歌、也不产生 DoT，两只手都留在候选域（歌估值、DoT 净威力账）。它提供的是读数与五条恢复门。
- **恢复网格看不见歌轴余量（有意）**：`BardRecoverySongGrid.Solve` 与 `BardSongModel.TenureMs` 仍按 `BardSongCycle.LayoutFor(cycleMs)`（余量 0）算段长与切点，不读 `BardSongCycle.DefaultCycleSlackMs`。唯一理由是让 `death-recovery` 矩阵在"歌轴买了余量"之后仍保持 **48 planned / 46 run / 2 skipped / 0 failed** 逐位可比——恢复网格判的是"歌按循环被推迟"，不是毫秒级的切点提前量。

# 死前爆发相位

`BardBurstPhase` 三个值：

| 相位 | 判定 | 恢复行为 |
|---|---|---|
| `BurstJustOpened` | 死亡时三件爆发 buff 仍在，或本窗刚开不到 5 秒 | 到下一个 120 秒周期之前不补开爆发开关 |
| `BurstNotYet` | 没有爆发 buff，但三件开关里至少两件已就绪或 10 秒内就绪 | 当前窗还开着时正常开窗 |
| `BurstPassed` | 爆发已过，复唱还远 | 走普通循环 |

- 分类：`BardRecoveryController.ClassifyBurstPhase`；阈值 `JustOpenedWindowMs` / `BurstSoonMs` 是常量。
- 保持点锚在**时间轴声明的爆发窗**上：`EnterDeath` 先用 `DeclaredBurstWindowStartMs` 找包住死亡时刻、且 `Mode == Allowed` 的那一窗的 `StartMs`；窗终点 = 声明起点 + `BardObservation.PartyBuffDurationMs`（20 秒，与观测层同源），释放点 = 声明起点 + 120 秒。没有声明窗时才退回策略自 buff 的上升沿（按死亡当帧的 `state.ElapsedMs` 换算成时间轴时刻）。
  用声明窗是因为自 buff 边沿会被歌网格推迟：lindwurm 第 2 窗声明 122 200 ms 才开，爆发头（猛者）到 129 100 ms 才落地；拿自 buff 边沿当锚，复活帧（138 000 ms）读到的是"这一窗才开了 8.9 秒、还剩 12.2 秒"，判据按"补交拿回来的更多"放了行，战斗之声在 138 600 ms 就交了出去。声明窗下同样的两帧读成"已开 15.8 秒、只剩 4.2 秒"，保持成立。
- `BurstJustOpened` 的门保持到 `窗起点 + 120 秒`；到点后按复唱正常开下一窗（`BardRecoveryController` 的 `_holdBurstUntilNextWindow` / `_burstReleaseAtMs`）。
- 死亡期间 `BardSessionMemory.BurstWindowStartMs` 冻结（`TrackBurstWindow` 只在活着时更新），复活后沿用死前窗起点到窗关/下一窗；不再在死亡/复活边沿清零，否则复活帧会把窗起点重盖成复活时刻。
- 测试：`DeathEdgeClassifiesTheBurstPhaseFromTheLastLiveFrame`、`JustOpenedBurstIsHeldUntilTheNextCycle`、`PassedBurstDoesNotArmTheHold`、`RecoveryBurstHoldTests`（6 条判据）、`DeathBurstAnchorTests`（`DeclaredBurstWindowAnchorsTheHoldInsteadOfTheSelfBuffEdge`、`TheReopenedHeadStaysHeldUntilTheNextDeclaredWindow`）。

# 恢复期的三条硬规则

1. **复活后 10 秒内不重上已经在目标身上、且剩余还多于 3 秒的 DoT**（「掉了才补」）：`_dotGuardUntilMs = 复活时刻 + RecoveryDotGuardMs`，`BlocksDotAfterResurrection` 只 mask 已有那条 / 两条都在时的伶牙俐齿；剩余 ≤ `DotRefreshRemainingMs`（3 秒）或本就没挂的仍可补。测试 `DotsWithMoreThanThreeSecondsRemainingAreNotReappliedAfterResurrection`、`DotsAboutToFallOffAreReapplied`、`MissingDotIsStillAllowedWhileTheOtherIsHeld`、`GuardStopsAfterTheRecoveryDotWindow`（`RecoveryDotGuardTests`）。
2. **歌按循环里的下一首算，不跳歌**：死在军神时下一首是放浪神；放浪神要等爆发窗，这期间没歌是预期的恢复状态（`RecoverySongDeferred`）。换歌本身由 `SchedulePlan.SongAxis` 的排班项强制交出；`NextSongInCycle` / `RecoverySongShouldWait` 只回答"恢复完成了吗"；测试 `DeathDuringArmysDefersWanderersUntilTheBurstWindow`。
3. **恢复预算 120 秒**：复活后 120 秒还没回正轨就停止计数（`RecoveryGcds` 返回 -1），不把长期缺口伪装成「恢复慢」。`RecoveryBudgetMs` / `UpdateRecovery`。

DoT 的补法与平时同一条账：L1 的 `BardDotRefreshGate` 净威力账决定这一发值不值，复活后 10 秒的 DoT 门由 `BlocksDotAfterResurrection` 进约束集。`RecoveryGcds` 量的是「复活 → 歌在唱 + 焦点两条 DoT 都在」之间提交了几个 GCD，只作诊断。

# 恢复期这一发终章交不交（`codaAtRf`）

终章的倍率只吃尾声层数：`BardDamageModifiers.MultiplierOf` 里 `m(c) = 1 + 0.02 × c`，而 `c <= 0` 被钳到 1 层（`stacks <= 0 ? 1 : stacks`），所以 **0 层与 1 层同为 1.02**；`BardPotencyScalings` 的 Encore 档位 700/800/1100 也按同一层数走。死亡把量谱资源清零（`BardGaugeModel.ResetToEmpty` 把尾声归 0），复活后层数只随唱过的歌往回涨，而 RF 的复唱是 **110 秒**——一交就是整个周期。

判据是纯比较（`Runtime/BardRecoveryCoda.cs`，与 `BardRecoveryBurstHold` 同族），不等式原文：

```text
m(c)        = 1 + 0.02 × c
overlap(x)  = clamp(min(windowEnd, x + 30s) − x, 0, 30s)    这一发 RF 的加成能盖住当前窗多久
castGain(c) = overlap(now) × (m(c) − 1)                     现在交：本窗剩下的覆盖 × 低倍率
waitGain    = 30s × (m(3) − 1) = 1800                       等到下一窗（那时三首都唱过、层数满）

不交 ⟺ c < 3 且 castGain(c) < waitGain 且 下一窗起点 − now ≤ 120 秒恢复预算
```

三档结论：3 层照常交（`castGain = waitGain = 1800`，倍率到顶）；1–2 层等（600 / 1200 都买不回下一窗的 1800）；0 层等（倍率被钳成与 1 层相同，交出去等于白丢一个复唱周期，引擎侧 `radiant-finale` 本来就带 `coda-count ≥ 1` 条件）。

落点：判据 `Runtime/BardRecoveryCoda.cs`；读数与按住状态 `BardRecoveryController.TrackCoda`（复活后 RF 第一次可交那一帧问一次判据，按住期间每帧看层数涨回来没有，放开时记 `CodaAtCast`）；候选域剔除 `BardRecoveryController.CollectCodaHold` → `Decision/BardPruneRules.Collect` 的 `RecoveryCodaHold` 家族 → `Decision/BardConstraintTag.RecoveryCodaHold`、`Decision/BardConstraintRoleMap`；只读读数 `BardPolicy.CodaAtRf` / `CodaHeldAtRf` / `CodaAtCast` 供矩阵取。**不加排班项、不动 `SchedulePlan`**：按住只影响候选域，排班到点的强交仍由既有 arbiter 提交（与 T4 同一条形状）。

两个读数分开记的原因：判据在「RF 第一次可交」那一帧读层数（`codaAtRf`），按住之后放开往往已经是下一窗、层数也涨了（`codaCast`）——「按几层判」与「按几层交」是两个数，三档分布看后者。默认矩阵 12 格都判在 1 层、落在 2 层；扩展矩阵 96 格判在 1 层，落地 1/2/3 层分别 4 / 56 / 36 格。

代价是实测可见的：默认矩阵里按住 RF 的 12 格（`t0`、`t120000` 各 boss × 1/2 目标）旧列一格都没动——那一窗的 30 秒读数里 RF 本来就不在窗内；扩展矩阵按落地层数分档看 `lossVsTwin`：落地 1 层 4 格 mean **−352.27**（这几格死亡反而比孪生高，因为孪生的 RF 落在了窗外）、落地 2 层 56 格 mean **173.84** / worst 1299.44、落地 3 层 36 格 mean **681.38** / worst 1447.74；落地 0 层（RF 没亮过）288 格 mean 249.97 / worst 1644.23。也就是说「按住到 3 层再交」的格平均净损失比「按 2 层交」高——这是死亡本身把节奏推走的价格，不是判据的方向错；`codaHeld` 与 `twin`/`lossVsTwin` 两列就是给这件事记账用的。按住解开后那条软禁令必须当帧就消失（`BardConstraintSource.Owns` 按族表判），否则放开之后 RF 仍被永久降权。B1 修复前后的扩展矩阵读数：mean **276.8 → 273.04**、落地 3 层 **737.65 → 681.38**（放开后 RF 能按 arbiter 提交，损失变小）、落地 2 层 173.13 → **173.84**（几乎不动，这一档本来就在下一窗之前交）、落地 0 层的 288 格 mean 249.97（新增基准）。默认矩阵 46 格逐位未变——它的 episode 都短到看不见放开那一刻。

# 终章门的软禁令（B1 修复）

按住 RF 期间，候选域靠一条 `ActionBan`（软、`Automatic`、无终点）把 RF 剔出去，来源串是 `BardConstraintRoleMap.RecoveryCodaHoldSource`。这条约束每帧由 `BardConstraintSource.Contribute` 重写进**临时**约束集，再由 `ContributeMerged` 并进持久集：并集时「自有来源的旧条目」要先被清掉，否则上一帧的禁令会一直留在持久集里。

原实现 `Owns(string?)` 是手抄的 10 项来源清单，独缺 `RecoveryCodaHoldSource`；`ContributeMerged` 因此把它当成「别人的」约束 `continue` 保留，`ShouldHold` 解除后这条无终点软禁令还挂着——RF 被永久降权到 episode 结束。修法是把 `Owns` 改成**按族表判定**：`BardConstraintRoleMap.IsOwnedSource(source)` = `ControlSource` 或 `TagOf(source)` 不是 `None`/`Other`；来源串只在 `BardConstraintRoleMap` 登记一次，新增一个 `HeuristicPrune` 家族不会再漏。

回归网：`BardConstraintRoleMapTests.EveryPruneTagRoundTripsThroughItsSource` 遍历 `Enum.GetValues<BardConstraintTag>()` 里所有 `SourceOf(tag) != null` 的族（并断言 `RecoveryCodaHold` 在内、族数 ≥ 6），`EveryPruneSourceIsClearedByTheNextMerge` 逐族注入后断言下一次 `ContributeMerged` 把它清掉；端到端 `BardSafetyLayerTests.TheCodaHoldShadowIsLiftedWhenTheNextWindowOpens` 用真 `BardResolver` + 真 `BardRecoveryController` 跑「活 → 死 → 复活 → 下一窗」，断言 hold 解除后约束集里该来源的计数归零。

# 歌复唱网格的摆位（T1 精化）

复活帧先回答两件事，再决定唱哪首（`Runtime/BardRecoverySongGrid.Solve`，入参多了「当前歌 + 剩余」）：

1. **还有歌在响，且剩余 ≥ 1 GCD（2500 ms）→ 维持当前歌，不改选**。歌单只决定「当前歌结束后唱哪首」，不为了换歌去切一首正在响的（`BardRecoverySongPlan.KeptSong` / `KeptSongRemainingMs`；控制器 `KeepSongReleaseMs` 收在同一常数上）。这条在死亡轴上**不会触发**——死亡清量谱（`SimulatedCombatWorld` 的死亡段 `ClearPlayerStatuses()` + `ResetGaugeToStart()`，`BardGaugeModel.ResetToEmpty()` 把 `Song` 置 `None`），复活帧没有歌在唱。它守的是「复活但歌还在」的另一类边沿（非死亡复位、读档、调试注入），单测直接摆这一帧。
2. **没有歌在响 → 摆位第一首的起唱时刻**：`firstEnds = now + CutDurationMs(首)`，`nextReady = now + 下一首复唱就绪`，`gap = max(0, nextReady − firstEnds)`；`gap > 0` 时先唱的那 45 秒会有一部分摊在必然的静默里，所以把起唱推迟 `startDelay = nextReady − (now + SongDurationMs)`（上界 `MaxStartDelayMs = 60 秒`，且推迟后 WM 落地仍要在网格目标 ±1 GCD 内），推迟期间**三首都不许唱**（`CollectRecoverySongSwitches` 的 `holdAll`）。

为什么这条修的是 `death-song`：死亡段在 47 秒、复活 55 秒，合法的只有军神（复唱 34 秒段），军神自然只有 45 秒——55.6 秒唱、100.6 秒就完，而放浪神要到 120.85 秒（0.85 秒那次 + 120 秒复唱），中间 20.25 秒没有任何歌能唱。原来那一发军神是「抢跑」：45 秒全烧在空档前，空档一分不少。摆位把它挪到 75.85 秒起唱、120.85 秒自然结束，正好交给放浪神。

读数：`eval --suite=death` 的 `death-song` `songLapse` **21 000 ms → 600 ms**（0.6 秒是切歌窗口本身），`recastMargin` −31 800 → −11 700 ms，objective 22 182 → 22 778、potency 25 140 → 25 815，恢复 14 GCD → 13 GCD；同一场 `weaveDenied` 在摆位落地的第二阶段曾出现 **5** 次（摆位期间 GCD 车道空转，宿主算出的剩余织入容量为 0），T1 的织入小修（跨帧按 `ConfirmedWeaveCount + SubmittedWeaveReservations` 判预算）之后**归零**，所以 `floors` 由 `FAIL(songLapse:death-song;weaveDenied:death-song)` 收成 `FAIL(songLapse:death-song)`——断档从 21 000 ms 降到 600 ms 是实打实的，这一条门槛（`floors` 要求两者都为 0）仍**没有转 PASS**，剩下的成本是那 0.6 秒切歌窗口本身。
代价同样在默认矩阵可见：`lindwurm/m1s/m2s` 的 `t60000` 六格 `songDelay = 7600 ms`，`post` 4 990→4 650、恢复 1→4 GCD、`lossVsTwin` +1290.17 / +754.45；其余 42 格的旧列逐位未变（48 格计划 / 46 实跑 / 2 跳过 / 0 失败也不变）。

# 恢复门与读数

命令：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll death-recovery `
  --allow-research --out=artifacts/reports/death-recovery
```

矩阵与门（`tools/AEAssist4.BardAI.Trainer/DeathRecovery/`）：

| 项 | 值 | 出处 |
|---|---|---|
| 默认矩阵 | 3 boss（lindwurm / m1s / m2s）× 8 个死亡时刻 × 1/2 目标 = 48 格 | `DeathRecoveryAxes.cs` 的 `DefaultDeathTimesMs`、`DeathRecoveryMatrix.cs` 的 `planned` |
| 扩展矩阵（可选） | `--matrix=extended`：3 boss × 9 个死亡时刻（6/15/25/47/55/95/115/125/135 秒）× 3 个死亡时长（8/15/25 秒）× 4 个 episode 长度（120/175/300/390 秒）× 1/2 目标 = 648 格 | `DeathRecoveryAxes.cs` 的 `Extended*` |
| 跳过规则 | episode 长度（有声明总长时与 boss 总长取小）< 死亡时刻 + 死亡窗 + 120 秒恢复预算 → skipped（不算失败）。扩展矩阵的 120 秒档整档跳过（装下至少要 128 秒），175 秒档只留 6/15/25 秒三档死亡时刻 | `DeathRecoveryMatrix.cs` 的跳过判据 |
| 门（五条，`failedGates` 里的名字） | `death-edge`（`DeathCount == 1 && ResurrectionCount == 1`）；`recovery-incomplete`（`recoveryElapsedMs < 0`，复活后 120 秒内没回正轨）；`recovery-over-budget`（`recoveryElapsedMs > 120 000`）；`burst-held`（结束时爆发门已释放）；`reopened-burst`（`phase == BurstJustOpened` 且复活后 10 秒内 `reopenedBurst == 0`） | 判据与汇总列表逐字未改：`DeathRecoveryMatrix.cs`、`DeathRecoveryReport.cs` |
| 只作诊断 | 30 秒 post/baseline 比值、`recoveryGcds`、`songDeferred`、`songHole`、`dotDown`、`wmAlign`、`burstOverlapS`、`coda`、`codaHeld`、`songKept`、`songDelay`、`twin`、`lossVsTwin` | `DeathRecoveryReport.cs` |
| 退出码 | 任一失败格 = 1 | `DeathRecoveryMatrix.cs` |

两套跑法（默认命令的输出目录与格式不变，新列只追加在右侧）：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll death-recovery `
  --allow-research --out=artifacts/reports/death-recovery
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll death-recovery `
  --allow-research --matrix=extended --out=artifacts/reports/death-recovery-extended
```

**读数**（本机，默认矩阵，命令同上）：

| 量 | 值 |
|---|---|
| 计划格 / 实跑格 / 跳过 / 失败 | 48 / 46 / 2 / 0（PASS，退出码 0） |
| 跳过格 | `lindwurm/t300000/x1`、`lindwurm/t300000/x2`（boss 总长 390 000 ms 装不下恢复预算） |
| `BurstJustOpened` 各格 | `reopened = 0`、`burst-held` 全 pass（修复前 `lindwurm/t130000/x1|x2`、`m2s/t130000/x1|x2` 四格 `reopened = 1`）；30 秒 post/baseline 比值 lindwurm 0.719 / 0.7028、m1s 0.9202 / 0.915、m2s 0.7811 / 0.6827（mean / worst）——`t130000` 那一发的代价是整发推到下一窗，比值因此低于抢交时的旧读数，这是保持本身的成本，不是回归 |
| `codaAtRf` / `codaCast`（默认矩阵） | 判决那一帧都是 1 层（12 格），落地时 2 层（12 格，全部 `codaHeld = true`，即「不交」那一侧）；未亮过 RF = 34 格；0/1/3 层 = 0 格。扩展矩阵里落地层数 1 层 = 4 格、2 层 = 56 格、3 层 = 36 格、未亮过 = 288 格，判决层数全部是 1 层（96 格） |
| `lossVsTwin`（默认矩阵） | mean **379.4** / worst **1670.24**，46 格全部有读数，`UNTESTED` = 0 格 |
| `dotDowntimeMs`（默认矩阵） | mean **4123.9** / worst **12500**，46 格全部有读数（46 格都非 0）；扩展矩阵 mean 4163.5 / worst 13100。口径：**活着、当前目标可选中，但两条 DoT 至少缺一条**的累计毫秒；死亡窗与目标不可选中的窗都不计入（`DeathRecoveryDotDowntime.Counts/Accumulate/Compute`，逐帧在 `EpisodeObservability.ObserveStatuses` 累加，渲染层只读这一格）。它是 T5「DoT 断档不升」的判据来源，仍属诊断列、不进五条门 |
| 扩展矩阵 | 648 planned / 384 run / 264 skipped / 0 failed（PASS，退出码 0，约 44 秒）；`lossVsTwin` mean 273.04 / worst 1644.23，`UNTESTED` = 0 格；孪生缓存只跑 18 个轴（4 个长度档 × 3 boss × 2 目标，扣掉装不下的组合） |

扩展矩阵为什么这么选轴：4 个长度档里 120/175/300 来自 design §9，第四个取 **390 秒**——那是 lindwurm 声明总长（正是 `trace --schedule=free` 的硬门轴），并且落在 m1s（515.9 秒）与 m2s（573.3 秒）的总长之内，所以三个 boss 都能真跑到 390 秒；每个 boss 只用自己那一条声明响应轴（`Test/AEAssist4.Simulation/Schedules/responses/{boss}.json`），没有派生第二套。`--matrix=extended` 的跳过只出现在「episode 长度装不下恢复预算」这一条，648 = 384 + 264 逐格对得上。

**孪生对照（`lossVsTwin`）**：每格跑一次无死亡孪生——同一 boss 轴、同一目标数、同一 episode 长度、同一条运气脚本（全部格子都没显式指定 `ProcScript`，所以运气档只有一个，缓存键里的 `luckProfile` 恒为 `default`），只把死亡段去掉。`lossVsTwin = twin.objective − 该格 objective`，正值 = 死亡造成的净损失。
- 缓存口径 `DeathRecoveryTwinCache`：键是 `(boss, targets, episodeMs, luckProfile)`——**不含死亡时刻**（孪生本身没有死亡），一次孪生跑完把该轴所有 watch window 的 baseline 一起取回，每格再取自己那 30 秒的一片，所以同一轴只跑一次。
- 孪生跑不起来（抛异常或 objective ≤ 0）时该格标 `UNTESTED`，`lossVsTwin` 读成 `UNTESTED`，不进 mean / worst，汇总里单列一行数量与原因（`- lossVsTwin: … UNTESTED = k cells (…)`）。精神与 `contracts/brd-fidelity-v1.md` 的 `UNTESTED` 一致：读不到就不下结论。

`eval --suite=death` 的 `songLapse` 口径：观测层只累计**活着且没歌**的帧（`EpisodeObservability.ObserveSongCast` 减去 `DeadOverlapMs`），死亡窗里唱不了歌的那段不算策略失误。`death-song` 原来是 21 000 ms，现在 **600 ms**（见下节「歌复唱网格的摆位」），剩下的 0.6 秒是切歌窗口本身。


出处：`artifacts/reports/death-recovery/report.json`（**本地生成的产物，不入库**，用 `--allow-research --out=artifacts/reports/death-recovery` 重跑即得）里的 `planned` / `run` / `skipped` / `failed` 四项，与同目录 `report.md` 的 `cells:` 行。两个跳过的原因逐字见 `report.json` 的 `skipped` 数组。

测试：`DeathRecoveryPolicyTests`、`RecoveryBurstHoldTests`（6 条判据）、`RecoveryDotGuardTests`（4 条）、`DeathBurstAnchorTests`（2 条）、`DeathRecoveryDotDowntimeTests`（4 条真值表，钉 `dotDowntimeMs` 的自由函数）、`BardConstraintRoleMapTests`（族表回环 + 每族下一次并集被清掉）、`BardSafetyLayerTests`（含终章门软禁令的端到端与「被世界拒掉的一发不占预算」）、`ResurrectionRecoveryTests`（含 `TwoIdenticalRunsAreBitIdentical`）。安全参数（`iron_jaws_safety`，判据在 `BardSafetyPolicy.TryGetForcedRefresh`）的验收看这里的全格与 DoT 断档，不看 aggregate（[tuning.md](tuning.md)）。

# 专题：120 秒循环中任意时刻死亡，复活后怎么摆

## 定位：被动输入，不做策略基因

死亡不能主动选择、纯负收益，所以不属于策略基因组（[strategy-discovery.md](strategy-discovery.md) 的基因组只管「可选的打法」）。它只出现在两处：

1. **场景族**：在任意时刻注入死亡，覆盖「循环的每个重要相位」。
2. **损失归因**：一场死亡 episode 必须与它的无死亡孪生对照，目标写成 `lossVsTwin = twin_objective − episode_objective`，不能用绝对 potency。

## 死亡语义

| 项 | 死亡时 | 复活后 |
|---|---|---|
| buff（歌 / 猛者 / 战歌 / 终章 / 药） | 清空 | 要重新上，按复唱 |
| 量谱资源（灵魂之声 / 诗心 / 尾声） | 归零（`BardDeathSnapshot` 记的就是这些） | 歌重新唱才回来 |
| 目标身上的 DoT | 不删、继续跳 | 可能已到期（死亡期 8–25 秒） |
| 复唱（歌 120 秒、猛者/战歌/终章、心碎充能） | 继续走 | 不因死亡而缩短或延长 |
| GCD 相位 / 爆发锚点 | 被打断（`_cycleAnchorMs` 是跨帧状态） | 没有自动重锚 |

一句话：死亡清空的是「能唱什么、能交什么」的资格，不是「还要等多久」。

## 三个缺口与现在的状态

1. **没有重锚** → **已闭合（T2）**：`BardScheduler.AlignCycleAnchor(in PlannerState, long anchorMs)` 由 `BardResolver` 在 WM 落地那一帧 `TryTakeCycleAnchor` 之后调用，把 `_cycleAnchorMs` 钉到网格目标（`wmTarget = W + k·120`，`wm = max(wmTarget, WM 就绪)`，偏差 ≤1 GCD 才对齐）。本节保留作历史说明。
2. **没有歌复唱网格** → **已闭合（T1）**：`Runtime/BardRecoverySongGrid.Solve` 枚举三首 × 起唱切点，选「最接近把 WM 推到网格目标」的那首，并给出 `StartDelayMs` 摆位；见上面「歌复唱网格的摆位」。旧的「按死前的歌推进下一首」一维规则只回答恢复完成没有（`NextSongInCycle` / `RecoverySongShouldWait`）。
3. **两条硬门是静态常数**：`RecoveryDotGuardMs=10_000`、`JustOpenedWindowMs=5_000`、`BurstSoonMs=10_000`。DoT 一条已按「剩余 > 3 秒才拦」降过（T5），爆发一条改成了锚在声明窗上的 `BardRecoveryBurstHold`（T4）；**这三条仍是常数**，只是判据形态从「写死行为」换成了「写死阈值 + 可验证的纯函数」，按剩余窗口动态求值仍是未做的部分。

## 五个可计算的问题

| # | 问题 | 判据（全部只需要「下一窗头」与「各歌复唱就绪」两个数） |
|---|---|---|
| A | 复活后先唱哪首、何时唱 | 用合法的歌桥接到下一个团辅窗头 `W`，让 `WM` 落地落在 `W ±1 GCD`。枚举：首歌 3 选 × 切点 ∈ [复唱就绪, 45 秒]。若 `W − now ≤ 45` 且 `WM` 合法：立即开窗、`WM` 落 now；否则选「最接近把 WM 推到 W」的那首，空档被迫时只决定放在窗口前还是后。 |
| B | 锚点重同步 | `wmTarget = W + k·120`；`wm = max(wmTarget, WM 复唱就绪)`。偏差 ≤1 GCD 就对齐；偏差大就保 WM 复唱节奏、放弃这一窗对齐——硬塞会让整条轴错位 40 秒以上。 |
| C | 尾声归零后的终章 | 终章倍率 `1 + 2%×Coda`（`BardDamageModifiers.cs:58`），1/2/3 层 = 1.02/1.04/1.06，Encore 档位 700/800/1100。复活后凑 3 层要三首歌 ≈120 秒，所以下一窗的终章大概率 1–2 层。要研究「这一窗还交不交终章」：终章是 oGCD、零 GCD 成本，成本是把 120 秒复唱推到下一窗；用「剩余重叠秒 × 1.02~1.06」与「推后 120 秒的代价」比。 |
| D | 爆发补交阈值 | 窗口内复活（剩 15 秒）：猛者是 oGCD、零成本、重叠 15 秒，且 120 秒复唱让下一发落在下一窗内 → 大概率「立刻交」；窗口前 7 秒复活（118 秒、窗 125）：现在交重叠 13 秒、留到 125 重叠 20 秒，若 episode 175 秒结束两者都只用一次，留更值。→ 「刚开完爆发就死的保持门」在第一种情况下方向是错的，要按 episode 长度算。 |
| E | DoT 优先级 | 死亡不删 DoT，但 8–25 秒死亡期会让它到期；歌的复利（诗心 / 灵魂之声 / Muse）通常高于一条 DoT。`dotGuard` 方向对，阈值应降成「剩余 ≤3 秒或已断才补」。 |

## 恢复规划器（可枚举，不需要求解器）

```
solve(rezMs, songRecastState, windowGrid):
  legal = { s : recastReady(s) <= now }
  if W_next - now <= 45:
      if WM in legal:        -> burst now, WM at now
      else:                  -> firstSong = argmin |WM_restart - W_next|   # 3 首 × 切点
  else:
      firstSong = argmax bridge to W_next                                   # 含「空档优先」分支
  burstNow = overlapGain(now, W) > shiftedRecastLoss()
  return (firstSong, wmRestartMs, burstNow, dotOrder)
```

输出四个量全部由 `(rezMs, 各歌复唱就绪, 120 秒网格)` 推出；它不新增策略面，只把现有三值表换成「按网格摆位」。

## 矩阵扩展与损失读数

`--matrix=extended` 就是这张专题表落地后的形态（默认矩阵仍是 48 格、命令与列宽不变）：

| 加什么 | 值 |
|---|---|
| 死亡时刻 | 6 / 15 / 25 / 47 / 55 / 95 / 115 / 125 / 135 秒（覆盖开窗前、窗内、贤者刚落地、循环尾） |
| 死亡时长 | 8 / 15 / 25 秒 |
| episode 长度 | 120 / 175 / 300 / 390 秒（390 秒 = lindwurm 声明总长 = `trace --schedule=free` 的轴，且在 m1s 515.9 / m2s 573.3 秒之内） |
| 配对 | 每格一次无死亡孪生，报 `twin` / `lossVsTwin` |
| 读数 | `songHoleMs`、`wmAlignErrMs`、`codaAtRf` / `codaCast`、`codaHeld`、`burstOverlapS`、`songKept`、`songDelay` |
| 规模 | 3 boss × 9 时刻 × 3 时长 × 4 长度 × 1/2 目标 = 648 planned；按「装不下恢复预算」跳过 264（120 秒档整档 + 175 秒档的 17 个组合），实跑 384、失败 0，单机约 43 秒 |

关键采样点只有三个：窗口内复活（补交判断）、窗口前 10 秒复活（留还是交）、贤者刚落地后死亡（歌复唱网格最坏）。`Death()` 三场（`DeathScenarioTests.cs`：death-burst 30 死/38 复、death-song 47/55、death-empty 115/123）只覆盖两个点；扩展矩阵把这三个采样点都铺进了 9 个死亡时刻，并且每格都有孪生对照。

## 与训练侧的关系

- 死亡场景进 `startState`/`phase` 族，被动注入，不新增搜索维度。
- 目标函数在死亡族上用 `lossVsTwin`，不用绝对 potency。
- 观测层的 `songHoleMs` / `wmAlignErrMs` / `dotDowntimeMs`（[strategy-discovery.md](strategy-discovery.md) 4.1）在这里是主读数。
- 决策级发现靠 regret ledger：在同一状态下比较「立刻开窗 vs 留到下一窗」「唱这首 vs 唱那首」，结果写成 gate 的条件，不是新的搜索旋钮。

# 第三阶段：T9 场景族 + T10 损失归因（2026-11-22 落地）

## T9：死亡做成场景的轴

一条死亡格只有三个坐标：**死亡时刻 × 死亡时长 × 轴长**。它们全部落在 `EpisodeScenario` 上，死亡段只经
`FightSchedule` 的 `PlayerDead` 段注入：

- 轴由 `DeathRecovery/DeathScenarioGrid.cs` 构造：`BaseAxis(length)` 只有填充窗（150 秒 = `[12s,18s)` 免疫 +
  `[70s,76s)` 不可选中；240 秒再加 `[180s,186s)` 与 `[215s,221s)`），每格用
  `DeathScheduleFactory.BuildDeath(baseAxis, deathAtMs, deathMs, targetCount: 1)` 现场造死亡段，孪生用
  `BuildBaseline(baseAxis, 1)`。**没有新增 `BardPolicyParameters` / `SchedulePlan` 字段，也没有新增
  `StrategyGeneKind`**——这条就是「被动注入，不新增搜索维度」的可测形式（`DeathScenarioGridTests` 钉住：
  每格恰好一段 `PlayerDead`、孪生一段都没有）。
- `EpisodeScenarios.Death()` = 三条既有轴（`death-burst` / `death-song` / `death-empty`，下标 0–2 不变）
  + 13 格网格；`TrainingWithDeaths()` 随之从 17 场变 27 场。

| 格 | 死亡时刻 | 死亡时长 | 轴长 | 复活边 | 权重 |
|---|---:|---:|---:|---:|---:|
| `death-kp-window-tail`（关键点：窗口内剩 15 秒复活） | 2 000 | 8 000 | 150 000 | 10 000 | 1.5 |
| `death-kp-window-before`（关键点：窗口前 10 秒复活） | 107 000 | 8 000 | 240 000 | 115 000 | 1.5 |
| `death-kp-mages-landed`（关键点：贤者刚落地就死，歌轴 43 300 ms 落地） | 43 300 | 8 000 | 150 000 | 51 300 | 1.5 |
| `death-g-pull` | 0 | 6 000 | 150 000 | 6 000 | 1.0 |
| `death-g-short` | 60 000 | 3 000 | 150 000 | 63 000 | 1.0 |
| `death-g-long` | 30 000 | 20 000 | 150 000 | 50 000 | 1.0 |
| `death-g-armys-landed` | 85 800 | 8 000 | 150 000 | 93 800 | 1.0 |
| `death-g-second-window-open` | 120 000 | 8 000 | 150 000 | 128 000 | 1.0 |
| `death-g-second-window-before` | 110 000 | 8 000 | 150 000 | 118 000 | 1.0 |
| `death-g-untargetable-edge` | 64 000 | 8 000 | 150 000 | 72 000 | 1.0 |
| `death-g-long-axis-begin` | 55 000 | 16 000 | 240 000 | 71 000 | 1.0 |
| `death-g-long-axis-mid` | 100 000 | 8 000 | 240 000 | 108 000 | 1.0 |
| `death-g-long-axis-tail` | 200 000 | 8 000 | 240 000 | 208 000 | 1.0 |

`FitnessWeight` 按类别给：三个关键点 1.5（与 `WindowedWeight` 同值），普通格 1.0（与 `Windowed` 的
1.0 同值）。格序固定，`eval --suite=death` 的打印顺序 = 这张表的顺序。

**损失口径（`lossVsTwin`）**：`eval --suite=death` 在原有 `aggregate objective=` / `tail score=` / `floors`
三行之后**追加**一块读数（`DeathRecovery/DeathTwinLoss.cs`），每格再跑一遍同轴无死亡孪生：

```
  lossVsTwin death-kp-window-tail cell=22080.88 twin=23600 loss=1519.12
  ...
lossVsTwin cells=13 mean=186.93 worst=death-g-long:-1546.77 (loss scale = twin objective - death objective; not the objective scale)
loss tail score=-1036.89 mean=186.93 worst=death-g-long:-1546.77 stdev=713.94 worstWeight=0.50 stdevWeight=0.50
```

三条既有轴没有同轴孪生（它们的轴本身就是死亡轴），所以损失只覆盖 13 格，报告里写 `cells=13` 而不是
「全场覆盖」。这块是 **loss 尺度**，不是第二个 objective：`aggregate objective=` 一行一个字不动，
损失也不进 `--fail-below` / `--fail-on-floors` 的退出码。尾部公式与 objective 口径共用同一份实现
（`SuiteTailScore.FromScores` → `WeightedStats`），只是不带 floors。

**本机读数**（`eval --suite=death --allow-research`，两次运行逐位相同，
`SHA256 35D9295ABA48BCB6AEAF487D5B61E14B36CA3F21317F270841682955B74E6C33`）：

| 量 | 值 |
|---|---|
| `suite=death schedules=` | 16（3 + 13） |
| `aggregate objective=` | 23173.88（120 秒归一） |
| `tail score=` | 22208.54 / mean 23173.88 / worst `death-g-long-axis-begin:22073.24` / stdev 830.04 |
| `lossVsTwin cells=13` | mean 186.93 / worst `death-g-long:-1546.77` |
| `loss tail score=` | −1036.89 / stdev 713.94 |
| `floors` | `FAIL(dotUptime:4 格;songLapse:8 格)` —— advisory，死亡族不是硬门（退出码 0） |

死亡族的 floors 变红是 T9 的**读数**，不是回归：`dotUptime` 掉在 4 个「死亡窗盖住 DoT 节拍」的格上，
`songLapse` 掉在死亡时长 ≥ 3 秒的格上——死着的那几秒本来就不该算策略失误，死亡族只把它们如实列出来
（`EpisodeObservability` 已扣 `DeadOverlapMs`，剩下的断档是真断档）。`Selection` / `Phase` 两族读数逐位未变。

## T10：兜底损失归因（不是 regret）

**为什么不用真 rollout**：`PriorityRolloutPolicy` 只接在 `ScenarioRunner` 的 FFLogs 参考集重放上，
它的候选面是「GCD / oGCD 的期望收益排序」；episode 链的 `IPolicyProvider` 宿主（`Scenario/RoutineHost`）
约束源明写「场景不模拟死亡」。恢复期的三个判定（爆发开关补交/留、第一首唱哪首、DoT 补/不补）全部发生在
`BardRecoveryBurstHold` / `BardRecoverySongGrid` / `BardRecoveryController.DotGuardUntilMs` 的**门**上，
rollout 的候选域里没有这两个动作可选，模型也没有死亡/恢复状态——真 rollout 在结构上产出不了这两类条目。
所以本阶段走的是**损失归因**：在同一相位桶里比两个分支的 `lossVsTwin` 组均值，报告首段与 JSON 的
`kind`/`regret` 字段都写明「这是损失归因，不是 regret」。

命令（`Analysis/DeathLossCommand.cs`，帮助文本在 `Program.cs` 的 `analyze death-loss` 段）：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll analyze death-loss --allow-research `
  --top=10 --verdict-margin=1 --opener=none --out=artifacts/reports/death-loss
```

- 产物：`report.md` + `report.json` + 控制台 top 表；`--opener` 默认 `none`（与 `eval --suite=death` 同口径，
  两份孪生读数才逐位对得上；`death-recovery` 矩阵用的是 `3g100`，那是它自己的口径）。
- 分组：`(类别 × 相位桶 × 分支)`，类别 = `burst-switch`（补交/留）/ `first-song`（首曲）/ `dot-refresh`（DoT 补/不补）；
  相位桶用 `BardBurstPhase`（`BurstJustOpened` / `BurstNotYet` / `BurstPassed`）。首曲取自
  `BardPolicy.RecoverySongPlan.FirstSong`，「保持」取自同一份 plan 的 `KeptSong`。
- 每条 top 条目：时刻（复活边）、类别、两个被比较的分支、两侧组均值损失、该格损失、`delta`、判定
  （`switch-to-<alt>` / `keep-<chosen>` / `within-noise`）、以及它对应的 gate 位置。
- 本机读数（两次运行逐位相同）：13 格 / 36 条 / top 10；top 里 `first-song` 6 条、`dot-refresh` 3 条、
  `burst-switch` 1 条（两类必备项都在，`Top()` 会把 `burst-switch` 与 `first-song` 各保一条）。

样例两条（原文）：

```
#1 at=93800ms first-song cell=death-g-armys-landed AP vs MB chosenLoss=237.18 altLoss=-1546.77 delta=1783.95 verdict=switch-to-MB
  gate: BardRecoverySongGrid.Solve (FirstSong / StartDelayMs) / BardRecoveryController.CollectRecoverySongSwitches
#10 at=93800ms burst-switch cell=death-g-armys-landed hold vs commit chosenLoss=5.87 altLoss=-248.08 delta=253.95 verdict=switch-to-commit
  gate: BardRecoveryController.CollectHeldBurstSwitches / BardRecoveryBurstHold (BardConstraintTag.RecoveryBurstHold)
```

读法：`cells` 列是桶的样本数，`cells=1` 的桶只是线索（要另开一次配对实验确认），不是结论；顶部条目
的 `delta` 是两个**组均值**之差，不是同一格内两个动作的 rollout 差。**本阶段不改任何默认值**：
`BardPolicyParameters` 的五个旋钮、`RecoveryBurstHold` / `RecoverySongGrid` / `DotGuardUntilMs` 的阈值
都没有动，报告里的建议只映射到既有 gate 的位置。

## 小修：摆位期只按歌、不按 GCD

`eval --suite=death` 的 `death-song` 曾从 `weaveDenied=0` 变成 5。逐帧追踪（`BARD_TRACE_WEAVE_DENIED=1`）
定位到 `BardResolver.IsWeaveBudgetSpent`：本周期已递交 2 发（上限 `MaxWeavesPerCycle = 2`）时，旧逻辑只要
「宿主报过一发落地/排队」就继续挡——但那些 hand-out 在不可选中段里被世界拒掉、从没落地，宿主报的
`ConfirmedWeaveCount + SubmittedWeaveReservations` 才是真正花掉的发数。修法两步：

1. 同一帧内（`SampledAtMs <= _weaveLastSubmitAtMs`）仍按自箍判，防止一帧里重复递交；
2. 跨帧改成按发数比较：`ConfirmedWeaveCount + SubmittedWeaveReservations >= MaxWeavesPerCycle` 才算花完。

读数：`death-burst` / `death-song` / `death-empty` 的 potency / expected / objective / gcd **逐位未变**
（27 575 / 33 368 / 24 331、25 815 / 31 657 / 22 778、26 860 / 32 741 / 23 527），`death-song` 的
`weaveDenied` **5 → 0**，`songLapse` 保持 **600 ms** 不反弹；新增格里 `death-g-pull` 的那 1 次 denied 也是
同一来源（一发落地、一发被世界拒），同一条修法一并归零。摆位期（`StartDelayMs > 0` 且 `holdAll`）本来就只
按住歌——`death-song` 的 GCD 数（59）比另两场高，摆位那 20 秒里 `burst-shot` 照常填充 32 发。



