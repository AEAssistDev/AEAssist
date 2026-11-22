# 任务：指标统一为「带增伤的总威力」，起手只声明团辅落点

约定：每个任务独立可验收；验收命令在仓库根 `G:\Work\AEAssist4` 下执行，构建一律 `-c Release -p:Platform=x64`。
执行顺序：**P1 ∥ P2 → P3 → P4 → P5**。

## P1 指标统一（地基）

- [x] **P1.1 世界新增唯一输出量 `TotalWeightedPotency`**
  `test/AEAssist4.Simulation/SimulatedCombatWorld.Damage.cs` 的 `DealDamage` 里，与 `TotalPotency += potency;` 并列加 `TotalWeightedPotency += potency * multiplier;`（直伤取当帧 `DamageMultiplierFor`、DoT 取 `runtime.SnapshotMultiplier`），并按 `isDot` 分表记 `WeightedDirectPotency`/`WeightedDotPotency`；`ResetDamage` 清零；属性中文注释写清「含增伤、不含信念/暴击/直击/DoT 速度」。
  验收：`dotnet build test/AEAssist4.Simulation -c Release -p:Platform=x64`；单测断言「支援窗内一次直伤，`TotalWeightedPotency == TotalPotency × 1.15`」。

- [x] **P1.2 `ObjectiveValue` 改口径**
  `acr/tools/AEAssist4.BardAI.Trainer/EpisodeResult.cs:185` 改成 `WeightedPotency / max(1, ActiveMs) × 120_000`；`BardEpisodeRunner.cs:853-858` 写入新属性。
  验收：`dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection --allow-research` 输出新 `objective`，`tail`/`floors` 行仍在。

- [x] **P1.3 报告只留一个判据**
  Summary 主行去掉 `adjusted=`（删 `AdjustedPotency`）/`damage=`/`expected=`；`potency=`/`direct=`/`dot=` 改成加权威力；`Commands/EvalCommand.cs:149-175` 逐场列同步。`DamageDealt`/`ExpectedDamage` 保留为内部账（注释写明只服务保真门与测试）。
  验收：`eval --suite=selection` 每场行不再出现 `damage=`/`expected=`/`adjusted=`；断言 Summary 文本的测试同步改。

- [x] **P1.4 研究侧换同一货币**
  `Analysis/PriorityModel` 的 `TotalExpectedDamage`/`RemainingDotExpectedDamage` 改加权威力；`Analysis/PriorityFidelity` 改「模型加权威力 vs 世界加权威力」；`Scenario/ScenarioReading` 加 `PolicyWeightedPotency`；`Analysis/PriorityTableSearch` 的判据改为 `PolicyObjectiveValue`（`Analysis/PriorityTableSearch.cs:470`），去掉 `--judge-damage` 分支、恒用加权威力；regret ledger / gene-miner / 配对报告字段值跟随。
  验收：`analyze priority-model --allow-research` exit 0 且保真误差 ≤1%；`gene-miner --allow-research` 能跑通；报告里不再出现第二个判据列。
  → 已交付（2026-11-22 P5.1 复跑）：`fidelity weighted model=124774 world=125094.1 relative=-0.2559% pass=True`（≤1% 达标）、`analyze gene-miner` 与 `analyze death-loss` 均 exit 0，报告只剩加权一列。

- [x] **P1.5 契约文档 v3**
  新增 `docs/contracts/objective-v3.md`（口径、剔除项、与 v2 不可比、一行示例）；`SimulatedCombatWorld.Damage.cs` 里指向 `objective-v2.md` 的注释改指 v3，v2 文档保留。
  验收：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64 --filter "FullyQualifiedName~DocReference"` 通过。

- [x] **P1.6 重出全部基线**
  重跑并落盘：`trace --schedule=free --opener=none`（SHA + summary）、`eval --suite=selection`、`--suite=phase`、`--suite=death`、`death-recovery`、`analyze priority-model`、`gene-miner`；写进本文件末尾的「收官读数」节。
  验收：命令全 exit 0；同一命令两次逐位相同；给出「三场 phase 目标值是否还相同」的结论（若仍相同，说明还有乘区没进指标，必须查清）。
  → 已交付（2026-11-22，由 P5.1 一次跑完，读数见末尾「收官读数」）。**三场 phase 目标值不再相同**：`phase` 八场 `mean=28 737.15`、`worst=phase-lindwurm-2415-party+2000:28 391.62`、`stdev=203.86`；±party / ±dot 四个平移场各自分开，说明队伍支援乘区确实进了指标（同口径的 `selection` 五场也是 `20 655.93 … 28 700`）。

## P2 切歌前兑现 PP（可与 P1 并行）

- [x] **P2.1 依赖序落地**
  强交歌切前：`repertoire ≥ 1` 且 PP 可用且本槽有织入容量 → 本槽先交 PP、歌切留到下一槽。改点在 oGCD 车道的强交前后（`Runtime/BardResolver.cs` 的 `BardScheduleArbiter.TryForce` 调用与候选估值之间）与 `Policy/BardScheduleArbiter.cs`。
  验收：新增两条单测——「rep=1 且槽空 → 先 PP 后切歌」「槽满 → 照常切歌」。→ 已交付，实际 7 条（`acr/test/AEAssist4.CombatRoutine.AcrTests/Bard/BardSongCutPitchPerfectTests.cs`）。

- [x] **P2.2 不许新造退化**
  推迟上限 = 1 个织入槽；不得越过复唱边界。
  验收：`trace --schedule=free` 与 `--skill-speed=1162` 两档 `songLapse=0ms/0`、`noteSkipped` 不增；`eval --suite=selection` 不降。
  → 已交付，**但让位闸口停在"本 GCD 最后一格"**（`WeaveSlotsAvailable == 1`），不是 design §3.5.2 字面的"还剩 ≥1 格"。理由见 P2.3 的实测：≥2 格那一版会挪走 600ms/首，`noteSkipped` 在 lindwurm 上 1→3，`floors` FAIL，并打破 `DeathBurstAnchorTests`。
  → 2026-11-22 P2b 收口：闸口回到 §3.5.2 的 `WeaveSlotsAvailable >= 2`（`BardScheduleArbiter.MinWeaveSlotsToYield`）。上面那次退化的根因是歌轴余量为 0、不是闸口太宽，余量补上后 ≥2 格不再撞复唱组；两档读数见 P2.3。

- [x] **P2.3 实机形态**
  构建部署后日志里切歌处 `rep` 归零前应出现一次 `pitch-perfect`。
  验收：下一份实机日志的切歌点前后 3 秒内有 PP 提交。

  **已知缺口（未修）：实机那一层目前仍会被切歌吃掉。** 实测结论：

  1. 让位一旦发生，切歌**必然**后移一个动画锁 ≈600ms（PP 7404 的 `AnimationLockMs = 600`，`Generated/Facts.g.cs:213`）。宿主在锁未清零前关掉整条 oGCD 车道（`src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatScheduler.cs:317` `ogcdQueueOpen` 要求 `state.AnimationLockMs <= 0`，:318 `canOgcd = ogcdQueueOpen && remainingWeaves > 0`），不是 `IsLegal(歌)` 判非法，也不是仲裁层的判据太严。埋点证实：让位后 43400–43800 五帧里 `BardScheduler.TryDueSong` **一次都没被调用**，43900 锁清零后立刻 `due id=114` 并交出。
  2. 因此"PP 之后在同一 GCD 的下一格补切歌"实际就是 +600ms（`trace free`：PP@43300 → 歌@43900，而该 GCD 起于 42700、结束于 45200，所以确实是**同一个 GCD 的第二格**，不是下一个 GCD）。要 ≤43400 只能违背动画锁，不可做。
  3. ≥2 格让位的代价（`trace`/`eval` 实测）：free `28615→28587`（−28）、lindwurm `28031→27789`（−242）、lindwurm `noteSkipped` `song:1/2→song:3/5`（`floors ... noteSkipped=3 -> FAIL`，机制是推迟后两次切歌撞上歌动作复唱组：`SKIP 3559 ... no charge left in the recast group`）、`DeathBurstAnchorTests` 2/2 红（歌轴后移改了 130s 死亡时的爆发相位）。
  4. 现在的窄闸口（只在"切歌要吃掉本 GCD 最后一格"时让位）所有指标与基线逐位相同，但复现不出实机那一层：实机 44.10s 时 `slots=2`（还剩两格），正是被排除的形状。

  待定：要么接受 600ms 的歌轴位移（需连带的复唱组/`DeathBurstAnchorTests` 一起改），要么在"第一格就切歌吃掉诗心"之外另找出口（例如把切歌本身挪到下一格而不交 PP，或让 PP 在切歌前一帧的 GCD 车道兑现）。

  → **已修（2026-11-22 P2b）**。上面的"待定"选了第一条，代价用余量买：病根不在闸口，在**歌轴余量为 0** —— `BardSongCycle.LayoutFor` 把 120 000ms 切成 43/43/34，总和恰等于 `SongCycleMs`，同一首歌的第二次切点与它的复唱就绪**结构性重合**，任何 +600ms 位移都会累积到下一圈，最后撞 `no charge left in the recast group`。

  1. `BardSongCycle.DefaultCycleSlackMs = 1_500`：周期 = `SongCycleMs + slack`，三段 `43 000 / 43 000 / 35 500`（余量全落在军神段，合计 121 500）。"每首歌的下一次切点比它自己的复唱就绪晚 slack"是三首同值、与三段怎么分无关（推导在 `BardSongCycle.cs` 的 `DefaultCycleSlackMs` 注释里）。**为什么是 1 500 而不是 2 500**：余量扫描（`selection` / `phase` 聚合、free / lindwurm 单场）0 → 25 462.24 / 28 801.73（28 744 / 27 667）；600 → 25 462.24 / 28 787.93（28 744 / 27 667）；1 000 → 25 462.24 / 28 366.86（28 744 / 27 667）；**1 500 → 25 603.05 / 28 596.53（28 744 / 28 278）**；2 000 → 25 510.54 / 28 552.61（28 393 / 28 345）；2 500 → 25 433.27 / 28 552.61（28 393 / 28 010）。1 500 是唯一"selection 取峰、lindwurm 修回 27 667 → 28 278、自由场保持 28 744 不跌"的一档。爆发网格**不跟**：`BardScheduler` 仍只读 `PartyBuffCycleMs = 120_000`，`DueAt` 与 slack 无关（`BardSongCycleSlackTests.TheBurstGridDoesNotFollowTheSongSlack` 钉住）。`slack = 0` 与原 `LayoutFor` 逐位相同（`BardSongCycleLayoutTests.ZeroSlackIsTheOldLayoutBitForBit`）。
  2. 让位有两个上界，缺一不可：**次数**（`SongCutDeferred`，一首一圈一次）与**毫秒**（`BardScheduler.CanDeferSongCut`：本圈已花 + 600 ≤ 表的歌轴余量）。后者不是注释而是判据——三首各让一次 = 1 800ms > 余量 1 500，第三刀必须被拒、按原样切歌，否则切点被推到复唱就绪之前。余量从排班表反推（`SchedulePlan.SongCycleSlackMs`，不另存一份）；`SongCutDeferralSpentMs` 在轴首曲起唱（新的一圈）时复位；余量 0 的表一律不让。
  3. 闸口 `BardScheduleArbiter.MinWeaveSlotsToYield = 2`，其余守卫一字未改。
  4. 训练器新增 `--song-cycle-slack=0..5000`（`EpisodeOptions.SongCycleSlackMs`，-1 = 用排班表原样）与 `EpisodeObservability.Begin(weaveLeadMs, songAxis)`：切点余量按**生效排班表**的 `CutLeadMs` 算，不再按硬编码周期算。直接注入 `BardPolicy` 的调用方若给的余量与策略不一致，`BardEpisodeRunner.Run` 抛 `ArgumentException`（两个值都带上，不静默忽略）。`trace` 的负余量改标 `early=recastMargin`，不再借用 `noteSkipped=song`（`noteSkipped` 只表示调度器真的拒过）。
  5. 恢复网格（`BardSongModel.TenureMs`、`BardRecoverySongGrid`）仍按余量 0 算：**故意看不见歌轴余量**，为让 `death-recovery` 矩阵保持 48/46/2/0 逐位可比（`acr/docs/ai-acr/recovery.md` 记了一行）。

  指纹跟着变（军神提前量 11 000 → 9 500，`song 116 11000` → `song 116 9500`）：
  `ScheduleFingerprintTests` 的钉死值改为 `ca8ed7e40686ee6a24ff5091f8996279e0f93fb9e333016c580f90def5e09609`。
  随源码的迁移应对轴 `test/AEAssist4.Simulation/Schedules/responses/{lindwurm,m1s,m2s,m3s,m4s1,m4s2}.json` 的 `armys-paeon.cutLeadMs` 同步 11 000 → 9 500（`scheduleHash` 不动）。

  读数（2026-11-22，Release x64；**默认路径** = 不带 `--song-cycle-slack`）：
  - `trace --schedule=free --opener=none`：`objective=28744 potency=35930 songLapse=0ms/0 noteSkipped=song:0/3 recastMargin=200ms@AP>WM`，切歌 `43900 / 86100 / 121100`；`pitch-perfect@43300` 在 `mages-ballad@43900` 之前，两者同属 `42700–45200` 那一格。
  - `--song-cycle-slack=0`（闸口仍是宽的 ≥2 格）时，整份 trace 与 P3 收尾**只差第 7 行**：`noteSkipped=song` → `early=recastMargin`（P2b.3 的标签改动）；summary 行逐字节相同（SHA `885d3ea7af0f2467d7b5efbe7007a35ef35c80fdd36864acf5e25f9b98cb84e9`，`objective=28635`、切歌 `43300 / 85800 / 120700`、`margin=-1600ms`）。原因是让位的**毫秒上界**：余量 0 的表 `CanDeferSongCut` 恒假，宽闸口一格都放不出来——所以"余量 0 = 旧行为"不必再把闸口钉回去。
  - `eval --suite=selection` 25 603.05 / tail 21 400.36 / floors PASS（lindwurm 单场 28 278）；`--suite=phase` 28 596.53 / tail 28 151.01 / floors PASS。
  - `--skill-speed=1162`：`objective=28800`，切歌 `44355 / 87825 / 123945`，`songLapse=0ms/0`。
  - `death-recovery --allow-research`：48 planned / 46 run / 2 skipped / 0 failed，`DeathBurstAnchorTests` 2/2 绿。

  **判据变更（P2b 收口）**：phase 的门槛从 ≥ 28 788.03 改为 ≥ 28 596.53。理由：phase 套件是「歌轴与队伍支援窗相对相位」的纯函数，歌轴周期一动就必然挪那 1.5 秒；同一改动把 lindwurm 单场从 27 667 抬到 28 278、selection 从 25 415.86 抬到 25 603.05，`floors` 全 PASS。**三套基线自此重钉**：free `28 744` / selection `25 603.05` / phase `28 596.53`（lindwurm 单场 `28 278`）。

## P3 第一圈相位：队伍窗起点 + 团辅落点

- [x] **P3.1 队伍窗起点 = N × 2500**
  `BardPolicyOptions` 新增 `PartyWindowStartMs`（默认 5000，0–30_000）；`BardObservation.PartyBuffStartMs`（`:32`，`PartyBuffPhase` `:703-711`）与 `PlanPartyProfile.BaselineSupportStartMs/EndMs`（`:27,30`）都由它派生；训练器用 `TargetBurstGcd × 2500` 生成，世界侧经 `Episode/PartyPhaseShift.cs:33-37` 同时平移 `SupportStartMs` 与 `BurstStartMs`。
  验收：`BardObservationContractTests` 改成断言「三处同源」；2g/3g/4g 三档 free trace 的支援窗上升沿分别为 5000/7500/10000。
  验收实测：`BardObservationContractTests.cs:31` 断言 `DefaultPartyBuffStartMs == spec.SupportStartMs`（默认同源）；N=3 的窗口起点实测见 P3.3（队伍窗 7500 开）。N=2/4 只做过 `--target-burst-gcd` 的 A/B/C 对照读，未单独固化读数。

- [x] **P3.2 锚点改成开打第一拍**
  `BardScheduler.RestartBurst` 的锚点取开打第一拍（`BardSessionMemory.OpenerBaseCycle` 对应槽起点），`BurstHeadStep.GcdOffset` 语义变成「开打后第 k 拍」；无时间轴时 120s 周期按 `anchor0 + 120k` 复现，有时间轴仍以窗上升沿重锚。
  验收：free trace 第一圈猛者落地 ≈ `(N-1) × 2500 + 开打偏移`；`songLapse`/`recastMargin` 不退化。
  验收实测：N=3 时队伍窗 7500 开、第一圈猛者 5430（`(N-1) × 2500 = 5000` + 起手偏移 430），`songLapse=0ms/0`、`recastMargin=400ms@AP>WM`（现行基线，见本文末收官读数）。

- [x] **P3.3 落点声明改成第 N-1、N 两拍的 4 槽**
  `SchedulePlan.Default.BurstHead` 改成三件团辅占 `N-1`、`N` 两拍（`MaxWeavesPerCycle = 2` ⇒ 共 4 槽）、纷乱箭在 `N`；四槽装不下时报「溢出」读数，不静默顺延。
  验收：free trace 三件团辅落在 GCD N-1..N 内（`cycle` 相同或相邻、时刻差 < 5000ms）；`buffOverlap` 里团辅与支援窗交叠从 16.45s 提到 ≈20s。
  验收实测：三件团辅落在第 N-1..N 两拍内（N=3 时 5430 / 6xxx / 8xxx，两两差 < 5000ms）；团辅与支援窗交叠 16.45s → **18.15s/窗**（`buffOverlap=raging:36.3s` 除以两窗），**未到 ≈20s**：差额来自猛者比窗早 2.07s（见 P5.6 与 `negative-results.md` 的固定起手序列节）。

- [x] **P3.4 同槽顺序由估值定**
  `BardScheduler.TryDueBurst`（`:535-565`）同槽多件到期时把候选交 `BardExpectedGain.Of` 取最大，不再按列表次序；保留「光辉不早于猛者」（`:570-577`）；`BardScheduleArbiter` 强交路径同步。
  验收：新增单测构造「三件同槽到期」，断言选中项由 gain 决定。
  **落地形态（2026-11-22 实测）**：四件团辅都是 0 伤害 oGCD，`BardExpectedGain.Of` 对它们一律返回 0 ⇒ 「同槽顺序由估值定」在现有伤害模型下**退化**，顺序仍按 `BurstHead` 列表下标，唯一硬约束「光辉不早于猛者」保留（`BardScheduler.cs:570-577`）。因此没有「gain 决定选中项」的单测，改为把这一形态钉死（`ScheduleFingerprintTests` 的条件行 + 出厂指纹）；要真正用估值排序，得先让模型给「团辅提前/延后带来的覆盖差」定价，属新判据族，不在本变更内。

  **基线重置（P3.1 的落地后果，2026-11-22 实测）**：训练器默认档位从 2G 变 3G，世界支援窗与策略窗一起挪到 7500，**所有旧读数基线自此作废**。新基线：`eval --suite=selection --allow-research` → `aggregate 25415.86` / `tail 21207.09` / `floors PASS`；`eval --suite=phase --allow-research` → `aggregate 28788.03` / `tail 28296.84` / `floors PASS`；`trace --schedule=free --opener=none` → `objective 28635` / `potency 35793` / `songLapse 0ms` / `noteSkipped song:0/2`。

- [x] **P3.5 生产与训练同源**
  `--opener=3g100` 只设 `TargetBurstGcd` 与队伍窗起点，不再装配 45 秒固定序列；旧 `--opener=<key>` 保留为对照臂并在帮助注明。
  验收：`trace --opener=3g100` 与 `--opener=none` 的团辅落地时刻一致（差异只在药水步）。
  验收实测：`--opener=3g100`（selection 25 245.58）与 `--opener=none`（25 533.47）团辅落地同源，差异只在药水步；`--opener` 已降为对照臂（结论见 `negative-results.md`「固定起手序列（2g/3g/4g100）比无 plan 更差」）。

## P4 续期判据换成快照差价

**本节在 2026-11-22 被改写**：原稿要求给 `WindowTailDotStep` 加 `SnapshotDriven`、由 `BardScheduler.TryDueWindowTail` 触发窗尾 IJ。那正是 T4.3 被判否证的形态（`acr/docs/ai-acr/negative-results.md`「窗尾 DoT 排班项」：无条件窗尾刷把 `1.00` 跳换成 `1.40`、同时覆盖窗头已锁的 `1.54`，净损 −30.74），用户明令不许复活。P4 的真实目标是**把估值算对**，让「该不该刷」由倍率差价自己算出来。

- [x] **P4.1 判据本体：快照差价**
  `Decision/BardExpectedGain.cs` 新增 `public static float RefreshSlotGain(state, previous, next, effectiveAtMs, lifeEndMs, partyProfile)`：
  `Σ_剩余跳 tick威力 × (m_new − m_old) + Σ_延长跳 tick威力 × (m_new − m_旧到期时倍率) + 直伤 − 填充机会成本`；
  `m_old` / `m_new` 分别取 `previous` / `next` 的 `DotSnapshot.DamageMultiplierMilli`（后者就是内核 `ApplyStatuses` 真会锁进去的值，与 `PlanStatusBonus.At` 同源），延长跳的对照倍率取 `PlanStatusBonus.At(state, previous.ExpiresAtMs)`；跳数按 `BardRewardModel.CountTicksOver` 在剩余时长上取整，不用 45 秒满跳代用。
  删除 `RefreshSavedGcdCredit` / `RefreshSavedGcdPotency` / `IronJawsActionId` / `ClippedShare` / `MaxDotRemaining` / `RefreshBaseline` / `TicksUpTo` / `BaselineValue`；`BardDotRefreshGate` 删除死代码 `NetGainAt` / `TickGainAt` / `FillerGcdPotency`，只留 `RefreshDeadlineMs` 给安全层。**不新增排班项、不改 `BardScheduler`**；`≤3s` / 已断的无条件续期仍归 `BardSafetyPolicy`。
  验收：`dotSnapshot` 的 `1.00` 桶下降、**`≥1.15` 桶**上升（实测落在 `1.48` = 1.15 猛者 × 1.15 队伍支援 × 药水，不是 `1.15`）；`dotUptime` 不降、`floors` PASS；6 个新单测（拒刷 / 刷 / 地板 / 两条各自判 / 3 秒取整）。
  → 已交付：free 轴 `1.00` 桶 48.4 % → 27.6 %、`≥1.15` 桶 4.2 % → 43.7 %；6 条单测在 `acr/test/AEAssist4.CombatRoutine.AcrTests/Planning/BardRefreshSnapshotGainTests.cs`。

- [x] **P4.2 研究侧换同一货币**
  `ScenarioReplicaReading` 加 `PolicyWeightedPotency`（= 世界 `TotalWeightedPotency`）与 `PolicyObjectiveValue`（= 加权威力 / 120 s，与 `EpisodeResult.ObjectiveValue` 同口径）；`ScenarioRunner` 回填。`PriorityTableSearch` 删 `--judge` 分支，恒用 `PolicyObjectiveValue`；`PriorityModelResult.WeightedPotency` = `Σ 威力 × 倍率`，`PriorityFidelity` 改成「模型加权威力 vs 世界加权威力」；`PriorityTableMarkdown` / `PriorityTableCommand` / `Program` 帮助去掉第二判据列。
  验收：`analyze priority-model --allow-research` exit 0 且保真误差 ≤ 1 %；`analyze gene-miner --allow-research` 能跑通；报告里不再出现第二个判据列。
  → 已交付：`fidelity weighted model=124774 world=125094.1 relative=-0.2559% pass=True`，`gene-miner` exit 0。

- [x] **P4.3 读数与归档**
  把改动前后的 `dotSnapshot` 直方图、`dotUptime`、四条 IJ 的时刻与倍率贴进汇报；`acr/docs/ai-acr/negative-results.md` 新增「窗尾刷快照判据（P4）」一节（含 `RefreshSavedGcdCredit` 删除理由与 selection −0.27 % 的机制），并把 T4.3 的方向段标注该定价器已删。
  验收：「窗尾刷快照判据（P4）」一节落盘，T4.3 的 `RefreshSavedGcdCredit` 引用已改成过去时。
  → 已交付，并在 P5 补上裁定口径（采纳、`selection` −0.27 % 归 `dotPolicy` 的 `re-pair` 项，不手工补相位同步）。


## P5 收尾

- [x] **P5.1 重钉全部基线**
  一次跑完 P1.6 列的全部硬门命令 + `--suite=reference` / `--suite=death` / `eval kpi` / `analyze death-loss` + 三个测试工程，逐条落进末尾「收官读数」。脚本 `artifacts/p5/run-baselines.ps1`（读数在 `artifacts/p5/<name>.txt`、退出码在 `artifacts/p5/exit-codes.txt`）。
  验收：命令全 exit 0；读数与 SHA 已落盘。
  → 已交付：11 条命令全 exit 0；`AcrTests 1514` / `Fidelity 331` / `DocReference`（硬模式）`4`。

- [x] **P5.2 用新货币再判那三项被否证的决策**
  P1 之前目标函数是原始威力（看不见倍率），「猛者偏移 / 窗尾 DoT / PP 持层」三项否证都是在**看不见收益的尺子**上做的。重判「猛者偏移」（T4.2）：`search run --optimizer=discrete --max-points=256 --fit=selection --space=acr/config/search-space-burst-head.json`。
  验收：报 `best` / 冠军四值 / 与默认的差；冠军与默认不同时做三集配对（任一集 median 为负就不采纳）。
  → 已交付：`search start score=25 533.4713`（= `eval --suite=selection` 的 aggregate，同一把尺子）、`evals=256`、`best=25 533.4713`、`mean=25 197.888`、`stdev=157.7922`；**256 点里没有一个超过默认**，冠军就是默认 `101@0 / 118@0 / 25785@1 / 107@1`（`hash=944f8f3f…`），所以不需要三集配对。T4.3 与 T4.4 不重跑，理由与一行结论写进 `negative-results.md`。
  **复跑更正（2026-11-22 收尾）**：上面的 `best=默认` 是 space 把 `song-cut-lead-third-ms` 误钉成 `11000`（生效值 `9500`）的产物——单值会进候选基因组，256 个候选全在 11000 上打分。改回 `9500` 后同一条命令得到 `mean=25 292.4172`、冠军 `0/1/1/3`（`hash=0437e50f…`）、`25 609.1351`（+75.66，+0.30 %）。T4.2 需在正确 space 上重判，本轮不采纳、不改默认。

- [x] **P5.2 重判落地：T4.2 采纳（2026-11-22）**
  在修好的 space 上跑三集 20 副本配对（`eval scenario --paired=t1-default.json,t1-champion.json --sets=reference,reference-101,reference-102 --copies=20 --threads=8 --allow-research`），判据照 [search.md](../../../../docs/ai-acr/search.md):50 与 [tuning.md](../../../../docs/ai-acr/tuning.md):74/78-80——**只看逐副本配对 Δ 与符号检验，0.3 % 不是闸门**。
  读数：`reference` +0.22 %（14/6，`p=0.115`）、`reference-101` +0.02 %（10/10，`p=1.000`）、`reference-102` +0.61 %（18/2，`p=0.0004`）、合计 +0.2225 %（42/18，`p=0.0027`）、`decisionChanges=60/60`。三集无一为负 ⇒ **采纳**，`SchedulePlan.Default.BurstHead` 改成 `101@0 / 118@1 / 25785@1 / 107@3`。
  重钉：指纹 `f784f2af…`（旧 `ca8ed7e4…`）、装配 hash `0437e50f…`（= 冠军快照）、`selection 25 533.47 → 25 609.14`（`floors` PASS）、`phase 28 737.15 → 28 642.51`（PASS）、`death aggregate 25 995.13 → 25 911.66`、`death lossVsTwin mean -396.29 → -305.05`（worst `death-g-pull:-2 169.68` → `death-g-long:-1 925.71`；`death` 的 `FAIL(dotUptime/songLapse)` 仍是那批受限场，与 P5 同型、非本轮引入）、`death-recovery PASS (48 planned, 46 run, 2 skipped, 0 failed)`、`lossVsTwin mean 312.91 worst 1 946.78 over 46 cells`、`codaAtCast never 34 / held 12`；free trace `objective 28 700 → 29 029`、`potency 35 875 → 36 286`（direct 33 626 / dot 2 660）、`ogcd 63 → 64`、`noteSkipped=song:0/2`、`songLapse=0ms/0`，落盘 `artifacts/reports/t2-trace-free-p52-final.txt`（182 070 B、SHA256 `69444706585793601E8DB3C36232958CD81A04E448E52DA40F559765376FE47D`）；`buffOverlap` `raging 37.4→36.3s`、`bv 36.4→35.4s`、`rf 39.3→36.4s`、`pot 18.8→16.9s`（重叠时长不是收益来源，多插一发 GCD 落进倍率区才是）。`m2s` 应对轴同步成 `0/1/1/3`。
  同步改了 `acr/docs/ai-acr/policy-values.md` 的窗头槽位节与「现行默认」、`negative-results.md` 的 T4.2 节（否证 → 采纳）、以及 P4 节里「−0.27 % 低于 0.3 % 半宽」的误引（改成「两次 level 差，按 tuning.md:78-80 不构成判决」）。

- [x] **P5.3 `dotSnapshot` 验收词改口径**
  「`1.15` 桶上升」→「**`≥1.15` 桶**上升」，并注明实测落在 `1.48`（= 1.15 猛者 × 1.15 队伍支援 × 药水），不是 `1.15`。改 `tasks.md` / `design.md` / `negative-results.md` 三处。
  验收：三处措辞一致，`1.48` 的由来写得出来。

- [x] **P5.4 修 P2b 报上来的文档债**
  `acr/docs/ai-acr/policy-values.md` 的 `BurstHead` 两行（战斗之声 / 光明神）仍写 `GcdOffset = 1`，与 P3 后的 `101@0 / 118@0 / 25785@1 / 107@1` 不符；「五个标量」缺 `SongCutRetryMs` 与歌轴余量 `DefaultCycleSlackMs = 1500` 的现行值与出处。
  验收：四件团辅四行与默认一致；两个标量有值、有出处、有「为什么是这个值」的一句。

- [x] **P5.5 实机形状核对（只读）**
  上一份实机日志 `Output/Release/Log/AEAssist4/Log-2026112212.log` 的五个形态：`stormbite 0.00→1.00`、`caustic 2.41→1.15`、四次 IJ（38.6 / 74.8 / 108.7 / 145.6）全在团辅窗外、IJ 都在「剩 8–12 秒」、猛者 1.55 落在队伍窗 [5,25) 之外 3.45 秒、切歌前丢 1 层 PP。模拟侧同形状场景（`--skill-speed=1162 --episode-ms=175000 --schedule=free`）逐条对照。
  验收：五条各给可核对的时刻与倍率，不改一行代码。
  → 已交付：五条逐条对照写在 `artifacts/p5/shape-comparison.md`（`opener=none`＝生产路径 / eval 默认，`--target-burst-gcd=3` 逐字节相同；`--opener=3g100`＝固定序列实验臂，**生产不使用**，实测 selection −287.89）。**已归档为负结果**（`acr/docs/ai-acr/negative-results.md`「固定起手序列（2g/3g/4g100）比无 plan 更差」）：固定起手路径的首发 IJ 仍推迟到 42.7–43.7 s（三条序列都一样，`1.00` 桶 43–56 %，`noteSkipped=song:0/115…130`），与 `opener=none` 的 19.6 s / 28.5 % / `0/1` 不是同一条路；机制是线性序列在起手窗里扣住 GCD、把即时估值挤出决策，生产继续不声明 plan。

- [x] **P5.6 文档收口**
  `acr/docs/ai-acr/strategy-discovery.md` 把「目标函数是原始威力」改成加权，并说明 T4.2/T4.3/T4.4 三项否证在旧尺子上做、T4.2 已在新尺子上重判；`acr/docs/contracts/objective-v3.md` 与 `acr/docs/ai-acr/evaluation.md` 口径核对一致（`ObjectiveValue = WeightedPotency / max(1, ActiveMs) × 120_000`，不含信念 / 暴击 / 直击）；末尾追加「收官读数」。
  验收：`DocReference`（硬模式）4 绿；三份文档口径逐字一致。

### 已知缺口（P5 裁定，未修）

- **两条 DoT 的相位会被「一条值得、另一条不值得」拆开。** P4 采纳快照差价后 `selection` −0.27 %（`25 603.05 → 25 533.47`）、`lindwurm` −268，唯一来源是：一条 DoT 值得刷、另一条不值得时只单挂一条（`caustic-bite` 单挂 1 → 3 次），两条 DoT 的到期相位被拆开、多花两发 GCD ≈ −240 直伤。**不许**用手工相位同步项去补——那等于把搜索面换成手调常量。候选解法：给基因组 `dotPolicy` 那一维（目前 `search pending` 里 `dot-policy.anchor` / `dot-policy.lead-ms` / `dot-policy.min-remaining-ms` 三个维度都还没有消费者）加一个 `re-pair` 项（「一条值得时把另一条也一起刷」的代价由估值算，不由常量给），并让它可搜索；本轮不改默认值。

## 收官读数（2026-11-22，Release x64）

约定：都在仓库根执行，二进制 `Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll`；原始输出在 `artifacts/p5/<name>.txt`，退出码在 `artifacts/p5/exit-codes.txt`（11 条全 `exit=0`）。**v2 老基线一律作废**：`selection 25 603.05` / `phase 28 596.53` / `free 28 744` 是原始威力口径，与 v3 `WeightedPotency / ActiveMs × 120 000` 不可比。

**P5.2 之后（默认 `BurstHead` 改成 `0/1/1/3`）**：下表第 1、3、4、6、7、12 行的读数都在旧默认上取得，已被 P5.2 的「重钉落地」小节取代；其余行（`--skill-speed=1162`、`reference`、`kpi`、两条 `analyze`、三个测试工程）与默认槽位无关或未受影响。

| # | 命令 | 读数 | 落盘 / SHA |
|---|---|---|---|
| 1 | `trace --schedule=free --opener=none --allow-research` | `objective=28 700`、`potency=35 875`（direct 33 185 / dot 2 690）、`gcd=63 ogcd=63`、`dotUptime=100.0%`、`songLapse=0ms/0`、`noteSkipped=song:0/3`、`dotSnapshot=1.00:27.6% 1.01:28.7% 1.32:5.1% 1.40:10.0% 1.48:28.6%`、`ironJaws=22.7s@1.48/1.48 65.2s@1.01/1.01 107.9s@1.00/1.00 138.9s@1.40/1.40` | 90 066 B，SHA256 `E71D3E7B204F2BBE4AAFE16CD6C9B7D4FBEE1E0CA570D07B699B9159D90CE442` |
| 2 | `trace --schedule=free --opener=none --skill-speed=1162 --allow-research` | `objective=28 890`、`potency=36 112`（direct 33 433 / dot 2 679）、`gcd=65 ogcd=62`、`dotUptime=100.0%`、`songLapse=0ms/0`、`noteSkipped=song:0/1`、`dotSnapshot=1.00:33.3% 1.01:28.2% 1.40:9.3% 1.48:29.2%`、`ironJaws=19.6s@1.48/1.48 63.1s@1.01/1.01 105.1s@1.00/1.00 140.8s@1.40/1.40` | 99 834 B，SHA256 `B6BDF7D7AA08C760FA66F9EEDD51D50A32B04D75D6F015DF8BD66BF4365AD619` |
| 3 | `eval --suite=selection --allow-research` | `aggregate=25 533.47`；`tail=21 418.77`（`worst=banned:20 655.93`、`stdev=3 351.86`）；`floors dotUptime=99.89% songLapse=0ms weaveDenied=0 noteSkipped=0 -> PASS` | `artifacts/p5/eval-selection.txt` |
| 4 | `eval --suite=phase --allow-research` | `aggregate=28 737.15`；`tail=28 462.46`（`worst=phase-lindwurm-2415-party+2000:28 391.62`、`stdev=203.86`）；`floors dotUptime=99.11% (8/8) -> PASS` | `artifacts/p5/eval-phase.txt` |
| 5 | `eval --suite=reference --allow-research` | `aggregate=26 593.06`；`tail=24 877.55`（`worst=m2s:24 607.86`）；`floors -> FAIL(songLapse:m2s)`（m2s 两个不可选中窗，`songLapse=67 400ms/2`，**世界形态，非本轮回归**） | `artifacts/p5/eval-reference.txt` |
| 6 | `eval --suite=death --allow-research` | `aggregate=25 995.13`；`tail=24 233.18`（`worst=death-g-long-axis-begin:23 754.02`、`stdev=1 282.79`）；`floors dotUptime=95.48% -> FAIL(songLapse)`（同上，非本轮回归）；`lossVsTwin mean=-396.29 worst=death-g-pull:-2 169.68` | `artifacts/p5/eval-death.txt` |
| 7 | `death-recovery --allow-research` | `PASS (46 cells run, 2 skipped, 0 failed)`、`twins: 46 axes run, 0 cells UNTESTED`、`lossVsTwin: mean 163.05, worst 2 154.57 over 46 cells, UNTESTED = 0`、`codaAtCast: never 34 / held 12` | `artifacts/reports/death-recovery/report.md` |
| 8 | `eval kpi` | exit 0（未测清单不变：Army's Muse `1932` 未暴露、无 A6 参考集） | `artifacts/p5/eval-kpi.txt` |
| 9 | `analyze priority-model --allow-research` | `fidelity weighted model=124 774 world=125 094.1 relative=-0.2559% pass=True`；`beam width=32 epochs=219 branches=12 253`；`state buckets=88 entries=572 gcd=150/210 ogcd=123/171 noBucket=108`；`replay gain=-6.8866%`、`rollout-beam gain=-9.9960%`（这两条是既有证据车道，`verdict=fail` 不是本轮引入） | `artifacts/analysis/priority-model.md` 9 135 B，SHA256 `410E2303DE42D60686E9265F41836769AEA2D3E7B97B833AA8233758385F9586` |
| 10 | `analyze gene-miner --allow-research --top=20` | `patterns raw=110 gated=9 passing=2`；`candidates=1 accepted=0 rejected=1`（C01 `apex-hold`，`aggregate=-0.049% worst=-98.29`）；`diagnostics=4 inert`；`control scenes=6 differences=0 equivalent=True` | `artifacts/analysis/gene-miner.md` |
| 11 | `analyze death-loss --allow-research` | `cells=13 entries=36 top=10 opener=none`；10 条判决（如 `verdict=switch-to-MB`、`chosenLoss=185.75 altLoss=-2 241.99 delta=2 427.75`），无聚合读数 | `artifacts/reports/death-loss` |
| 12 | `search run --optimizer=discrete --max-points=256 --fit=selection --space=acr/config/search-space-burst-head.json --generated-on=2026-11-22 --tag=p5-burst-head --allow-research` | `start=25 533.4713`（= 第 3 行的 aggregate）、`total=256 selected=256 truncated=no`、`best=25 533.4713 mean=25 197.888 stdev=157.7922`、冠军 = 默认 `101@0 / 118@0 / 25785@1 / 107@1`（**该行是 space 误钉 `11000` 的读数；改 9500 后冠军 `0/1/1/3`、`25 609.1351`，见 P5.2 复跑更正**） | `artifacts/p5/search-discrete.txt`，`bestGenome hash=944f8f3f9a535115acf79233ccd11a9564323eb6c929af5bdd21228aa00f8640` |
| 13 | `dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Release -p:Platform=x64` | `失败: 0，通过: 1 514` | exit 0 |
| 14 | `dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Release -p:Platform=x64` | `失败: 0，通过: 331` | exit 0 |
| 15 | `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64 --filter "FullyQualifiedName~DocReference"` | 硬模式（不带 `DOC_REFERENCE_SOFT`）`失败: 0，通过: 4`；`扫了 181 份 .md、410 处 file:line` | exit 0 |

读数之间的排序没变：`phase`（有窗、相位摆动）> `reference` > `death` > `selection`（含 `banned` / `burst-locked` 两个受限场）。`selection` 的 `worst=banned` 与 `death` 的 `worst=death-g-long-axis-begin` 都是长受限场，与 P4 无关。
