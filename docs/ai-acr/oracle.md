> 回答什么问题 / 读者 / 不回答什么：本文件记录「150 秒无轴单体木桩的最优解」这条研究方向的方法、读数与关闭理由；读者是准备提新方案的人。不回答 KPI 口径（见 [../contracts/brd-kpi-v1.md](../contracts/brd-kpi-v1.md)）与逐技能覆盖率（见 [evaluation.md](evaluation.md)）。

> **该方向已关闭，命令与实现均已下线**：`oracle` 子命令、`Oracle/` 目录与 `BardPlanningKernel.pruneCandidateDomain` 都不在当前代码中；本文只保留结论与读数，不要照它跑命令。负结果登记见 [negative-results.md](negative-results.md)。

# 木桩最优解（oracle）

## 它是什么

`oracle` 子命令用**训练器自己的跑道**（`TrainingWorld` + `BardEpisodeRunner`）和**生产同一个内核**（`BardPlanningKernel`）给「150 秒、无轴、单体木桩」算一条可执行的参考轨迹：

1. 发一帧（空 rotation），用 `BardStateProjector` 把帧折成 `PlannerState` —— 起点是生产起手那一刻，不是 `CreateStart()` 的满资源夹具；
2. 在**完整候选域**（`new BardPlanningKernel(..., pruneCandidateDomain: false)`）上做宽度受限的束搜索；
3. 把轨迹摊成 `(t, action id)`，交给 `SequenceRotationHost` 在同一个世界里重放，拿世界的真实读数对账。

产物：`artifacts/oracle/dummy-150.jsonl`（首行元数据，其后每行一个动作）。

```powershell
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Debug -p:Platform=x64 -- oracle --allow-research
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Debug -p:Platform=x64 -- oracle --allow-research --script
```

`--script` 当时走第二条路：**按技能优先级直接排**（`Oracle/BardOracleScript.cs`，现已下线），不搜索、不训练。GCD 车道按绝峰/爆裂/共鸣/终章/proc/DoT 维持/填充，编织车道按团辅→纷乱→完美音调→鹰眼→碎心→箭雨→侧风；两条车道的就绪判定一律问内核，不另写规则。它的价值是**可审计**：每一发都能指着一条优先级说明，而束搜索的取舍目前还依赖手写存量项。


## 为什么需要「关掉剪枝」

内核候选域上有七道**战术剪枝**：爆发窗外不带开关、锚序门、绝峰箭资源门、切歌门、完美音调层数门、碎心箭留存门、伶牙俐齿续期门。它们全部只影响「规划器挑不挑」，不影响「合法不合法」——玩家手按照样打得出。对在线搜索它们省时间；对**上界**它们是错的：被裁掉的域再搜也不是最优解。

所以 `BardPlanningKernel` 增加了 `pruneCandidateDomain`（默认 `true`，生产路径逐字节不变）。`oracle` 传 `false`，并由 `BardKernelCandidateDomainTests` 钉住两侧行为。

## 计时粒度

内核的动作步**不推进 `NowMs`**：GCD 写成 `GcdRemainingMs`、动画锁写成 `AnimationLockRemainingMs`，时间要靠等待步前进。内核自带的等待是「等到下一个 GCD 就绪」，这一步会跨过整个编织窗口，实测 150 秒里只排得进 19 发 oGCD。束搜索因此额外补一条「让动画锁走完」（+600 ms）的等待边，它才是连续织入的真实时间粒度。

## 排序启发式

分数始终是 ledger（`TransitionReward` 累加 + 终点 `HorizonScore`）。但**只按 ledger 排序**会让「现在补 DoT」「现在开团辅」这类延迟收益在束裁剪时被丢掉（实测 DoT 覆盖率 55%、团辅 0 次）。排序键因此额外加三项**只用于裁剪**的存量项：

- `HorizonScore`：已挂 DoT 在剩余视界里的跳伤；
- `(ProductAt(now) − 1) × 220 × min(12, 剩余 GCD)`：当前增伤乘区；
- `(ExpectedFactorAt(now)/基准 − 1) × …`：战斗之声那一类**发动率**增益（不在增伤表里，瞬时价值看起来是 0）。

它们不改变分数，只决定「留哪 512 条」。`oracle` 的输出第一行是 `score`（ledger），不是这些存量之和。

## 现在的读数（2026-11-08）

见 `artifacts/oracle/run.log` 与 `artifacts/oracle/dummy-150.jsonl` 首行。当前默认束宽 1 000，跑一次约 3–4 分钟。

| 束宽 | 搜索分 | 世界期望 | 偏差 | GCD / oGCD | 世界威力 | 账目 |
|---|---|---|---|---|---|---|
| 1 000（默认，确认式回放 + 填充） | 22 168 | 19 331 | 14.7 % | 47 / 24 | 17 210 | `submitted=68 dropped=9 pending=0 filled=3` |
| 1 000（确认式回放，无填充） | 22 168 | 15 996 | 38.6 % | 42 / 25 | 15 140 | `submitted=67 dropped=10 pending=0` |
| `--script`（优先级直排，旧） | 16 035 | 12 816 | 25.1 % | 34 / 15 | 11 870 | `dropped=15` |
| `--script`（优先级直排 + GCD 就绪等待） | 16 035 | 15 555 | **3.08 %** | 41 / 19 | 13 745 | `submitted=55 dropped=9 filled=5` |

**对照基准以 trainer 的 `trace` 为准，不是 `--ai-run`**：同一世界、同一产线策略、`scenario=free`、150 秒，`trace` 给出 `potency=30 545`（`gcd=63 ogcd=51 empyreal=90.9 % heartbreak=19 dotUptime=98.0 % buffDmg=31.4 %`）。`--ai-run` 的 23 180 是模拟器口径（Dalamud mock + 队伍 + 场景），两者不可比；oracle 现在只有产线的 **45 %**。

**回放口径**：确认式驱动（`SequenceRotationHost(sequential: true, gcdWindow:, weaveWindow:, gcdFillIn: 16495)`）——只有世界的车道真的能接这一发时才出手；方案行因缺 proc 等太久（GCD 2.6 s / oGCD 6 s）就记 `Dropped` 前移；GCD 车道被跳过的那一格用纯填充（爆发射击 16495）顶上，计入 `filled` 而不进对账分母。

这两条一起把账目第一次做干净：`rows=77 submitted=68 dropped=9 pending=0 skipped=0 reconciles=True filled=3`，偏差从 38.6 % 降到 **14.7 %**。剩下的 9 行丢弃是"搜索认为 proc 会来、世界没来"，是**战术**差距而不是回放器丢行。

**最关键的一条**：oracle 的世界威力（17 210）**仍低于产线 `trace` 的 30 545**，所以还不能当上界、Phase 2 不能开。

## 可达标的锚点：五场参考集上产线已高于手写 ACR（2026-11-08 复测）

单场 `scenario=free`、150 秒、同一世界与动作目录：

| 策略 | potency | GCD | DoT 覆盖 | buff 覆盖伤害 |
|---|---|---|---|---|
| 手写 ACR（`trace --rotation=handwritten`） | **31 720** | 64 | **100.0 %** | **37.3 %** |
| 产线 AI（`trace`） | 31 320 | 63 | 100.0 % | 33.0 % |
| 束搜索 oracle | 17 280 | 50 | 97.3 % | 27.3 % |
| 优先级脚本 oracle | 13 745 | 41 | 76.0 % | 35.8 % |

**但单场差 400 威力不等于策略差**：proc 的 RNG 键是 `(源, 生效时刻, 第几次提交)`（`BardRandomKey`），两条时间轴一错位就抽到不同的 proc 流——`refulgent-arrow` 16 vs 18 里有相当一部分是抽样差，不是决策差。真正的对照要看五场参考集（`eval --suite=selection`，同一批 seed / 场景）：

| 场景 | 产线 AI objective | 手写 ACR objective | 差 |
|---|---|---|---|
| free | 42 979 | 41 850 | **+1 129** |
| burst-locked | 23 843 | 24 433 | −590 |
| dot-locked | 27 806 | 28 365 | −559 |
| banned | 23 899 | 25 237 | **−1 338** |
| lindwurm | 105 092 | 97 859 | **+7 233** |
| **聚合（120 秒归一）** | **29 664.18** | 29 255.57 | **+408（+1.4 %）** |

结论：

1. **产线已在聚合与真实 boss 场（lindwurm）上超过手写 ACR**；"AI 只有最优解的 57 %"是拿坏 oracle 比出来的伪差距，作废。
2. 剩下的真实短板集中在**人为约束场景**：`banned`（禁用一部分技能）−1 338、`burst-locked` −590、`dot-locked` −559。这些场景里手写的固定优先级更会找替代动作，是 L1 估值可改的地方，不是 L2 位表的问题。

   `banned` 的 −1 338 单独查过，**不是替代动作的问题，是 120 秒这道截断**：手写在 114.2 秒把第二次光明神终章（110 秒复唱）打掉、115.7 秒接返场余音，因为它知道这场在 120 秒结束；产线把终章并进 120 秒的爆发簇（`raging-strikes` 121.3 秒才转好），在 120 秒里就只有一次。同一禁用条件跑到 150 秒，产线 **35 623** 对手写 **34 210**（+1 413），威力两边都是 25 460——所以这条差距是"知道击杀时刻"的产物，不是循环缺陷。真实战斗里击杀时刻来自时间轴且通常早于 120 秒的整簇，这条**不应当**用固定周期规则去补（否则会为了 120 秒的评测把团辅拆散）。

3. 因此 **Phase 3（L2 重构 + 重训）目前没有迫切理由**：位表的输入分布已与训练对齐（相位时钟修复后），聚合读数也在锚点之上。要做的是先把真机三条病根验完，再决定是否需要动 L2。
4. 团辅与歌轴次数两边一致（`battle-voice` / `radiant-finale` / `raging-strikes` / `barrage` 都是 2），真机 `battle-voice = 0` 是相位特征的分布偏移，不是决策结构——已由第二条修复处理。

## 已落地的第一条修复（2026-11-08）：DoT 续期回到伶牙俐齿

按上面的差距分解，生产 L1 接了两处（都在 `src/AEAssist.ACR.BardAI/Decision/`）：

1. `GreedyCandidates.Collect` 里接上 `BardDotRefreshGate.ShouldOffer(state, spec, enemy)`：两条 DoT 都还久、快照也不更高时，重铺/续期那一发不进候选域（与内核 `CandidateActions` 同一道门；生产里它此前是死代码）。
2. `BardExpectedGain.Of` 给伶牙俐齿补一项"省下的 GCD"（220 威力）：两条 DoT 都在且最近一条 ≤ `RefreshDeadlineMs` 时计入。不补这项，`DotDelta` 在快照没变时≈0，它只值 100 威力，永远输给填充 220。

读数（同跑道 150 秒 `trace`）：

| 指标 | 修复前 | 修复后 | 手写基准 |
|---|---|---|---|
| 威力 | 30 545 | **30 900** | 31 720 |
| DoT 覆盖 | 98.0 % | **100.0 %** | 100.0 % |
| stormbite / caustic | 2 / 2 | **1 / 1** | 1 / 1 |
| iron-jaws | 3 | 3 | 3 |
| refulgent-arrow | 13 | **15** | 18 |
| burst-shot | 35 | 35 | 31 |

`eval` 四场景平均 objective 29 464.95（`free` 30 900 / `burst-locked` 21 930 / `dot-locked` 22 480 / `banned` 19 250），DoT 覆盖除 `dot-locked` 外全部 100 %。Bard 全集 402 通过。

**下一步**：还剩 820 威力（3 发辉煌箭 + 1 发爆裂箭/绝峰箭）。proc 在手时被填充挤掉的路径还没定位——`refulgent-arrow` 在候选域里是 280 > 填充 220，输掉只可能是 proc 到手时 GCD 车道被更高威力的 Apex/Blast 占着，或 proc 到期。

**门禁**：`test/AEAssist4.CombatRoutine.Tests/Bard/BardActionCoverageTests.DummyFightKeepsTheBurstPackageAndDots` —— 150 秒木桩 DoT 覆盖 ≥ 98 %；`raging-strikes` / `battle-voice` / `radiant-finale` / `barrage` 各 ≥ 2 次且空转 ≤ 5 %；15 秒充能类（`heartbreak-shot` / `empyreal-arrow`）空转 ≤ 10 %。这三条今天全部满足。

**覆盖率的可用次数口径（2026-11-08 修正）**：旧公式 `floor(有效时长 × 层数 / 复唱) + 层数` 把"3 层 15 秒"在 150 秒里算成 33 次，而充能条是按单层复唱顺序攒的（`RecastState`：用掉一层扣一整轮），实际只攒出 13 次——`heartbreak-shot` 因此假报 42 % 空转。现在改成 `开场层数 + ∫dt/有效复唱`（逐帧读世界报的复唱，吃得下诗心的减 CD；再补采样首尾之外那段战斗时长），向下取整去掉"收尾那一发来不及转好"的尾巴，并与实际发数取大（模型读不到诗心减 CD 时不会算出负空转）。另加一条单体口径：整场敌人数 ≤ 1 时，AoE 形态（`rain-of-death`）不进表——它与 `heartbreak-shot` 共用充能组 9，单体场 0 发是正确的，不是 100 % 空转。修正后同一场读数：`empyreal-arrow:10/11(idle=9%)`，其余七项 0 %。

## 已知缺口（按优先级）

0. **内核 `Apply` 在事件裁决点直接返回 false（当前最大）**：`ApplyCore` 里 `BardMechanics.AdvanceTo(...)` 一旦让 `PlanEventEmitter` 停下（`emitter.Stopped`），这一发就整体失败。实测 `--script` 从 **t=92 400 ms** 起 GCD `Apply` 全部返回 false（`IsLegal` 仍说合法、`EnemyCount=1`、目标可选中、`InBurstWindow=true`），脚本只能按 600 ms 一格空转到 150 秒 —— 41 vs 产线 63 个 GCD 的缺口主要来自这里，不是优先级表。
   排查时还确认：`PlannerState.Enemies[i].Hp` 是 **0–100 的百分比**（`BardStateProjector.AddTarget` 用 `HpPercent` 覆盖 `MaxHp = 100`），不要当绝对血量去喂木桩。
1. **排序启发式是手写的，而且它比束宽更主导结果**：512 → 2 000 反而更差（23 853 → 22 423），说明分数由"留哪些路径"决定。四项存量项（220 威力/格、0.2 层诗心、250 威力/尾声、诗心档位）是读数近似；它们奖励"挂着存量"的路径，会挤掉"把存量变现"的路径。
2. **方案里仍有 9 行吃 proc 的假设**：`dropped=9` 说明还有 GCD/oGCD 依赖世界里不保证出现的 proc。下一步给这类动作在估值里乘"proc 出现概率"，或在候选域里直接禁用不可靠的 proc 链。
3. **纯自身伤害目标会把团辅排掉**：`BardRewardModel.DirectRewardOf` 对低威力 oGCD 只记直伤，战斗之声/光明神在单人木桩里近乎 0 —— 与真机 `battle-voice=0` 同机制。真机那半边已经用相位时钟修复处理（见上一节）；oracle 这半边仍要靠"团辅硬约束"或给估值补队伍窗权重。
4. **编织粒度**：600 ms 动画锁等待是近似；`weaveOpen=75/512` 说明编织窗口判定仍偏紧，oGCD 数量（24）低于真实可织入量。
5. **2 % 门未过**：束搜索 14.7 %，`--script` 3.08 %。

## 已落地的第二条修复（2026-11-08）：相位特征改读"开怪后经过时间"

真机团辅全程 0 次的根因是 `DirectiveFeatures` 的相位特征读 `state.NowMs`（进程单调时钟），而训练时它是"本场从 0 起算"。落地方式：

- `BardStateProjector.Project` 写 `state.PhaseNowMs = facts.ElapsedMs;`（`ElapsedMs` 是**本场战斗相对时刻**，训练与真机都从 0 起算；真机上它来自 `Encounter.CombatElapsedMs`）。
- `DirectiveFeatures.BuildState` 用 `phaseNow = PhaseNowMs > 0 ? PhaseNowMs : NowMs` 供特征 0 与 `PartyWindow`（特征 10–12）；未投影的状态（规划器/测试）退回帧时刻，与原行为一致。

与原「已回退」版本的区别：那次填的是 `TimelineElapsedMs`（时间轴时基，带开场余量），会把 `BardAiOpenerCadenceTests` 的返场余音从 11.5 秒挤到 12.6 秒。换成 `ElapsedMs` 后：

- `trace` 读数与修复前**逐位一致**（trainer 里 `ElapsedMs ≈ NowMs`）：free 30 900、gcd 63、`dotUptime=100.0%`、`buffDmg=31.4%`。
- Bard 全集 403 通过、全量 1469 通过（含 `BardAiOpenerCadenceTests`）。
- 新测试 `test/AEAssist4.CombatRoutine.Tests/Bard/DirectivePhaseClockTests.cs` 三条：帧时刻很大 + 相位在窗内 → 特征 10 = 1；同样帧时刻 + 相位在窗外 → 0；未投影时退回帧时刻（并钉住"帧时刻 5 000 000 落在窗外"就是旧病）。第三条 `TheProductionPolicyStillFiresThePartyBitOnARealGameClock` 把**生产权重**（`DirectivePolicyResource.Load()`）接上：真机时钟 + 第 10 秒相位时 `Party` 位必须亮，把相位退回帧时刻必须灭——它守的是"特征修好之后这一位还够得着"，不只是"特征算得对"。

**预期效果（需真机复测）**：`Party`/`Finale` 位在开怪后第 5–25 秒、之后每 120 秒的第 5–25 秒才有正区间——与队友团辅窗对齐。真机 199 秒应能看到 `battle-voice`/`radiant-finale` 至少各 1–2 次，而不是 0。若真机仍不开，下一个嫌疑是 `barrage`/`party` 位的权重偏置（bias −0.07 量级）压过特征项，需要重训而不是再改时钟。

## 已落地的第三条修复（2026-11-08）：切歌"到点即唱"

（注 2026-11-09：§7 Step 3 已删掉 `scheduledSong` 升 Fire 与切歌门的"必须周期下一首"判据——三首歌各自靠 Fire 位与 `BardSongValue.Delta` 竞争，位全灭时歌也照唱。本段保留作历史分析。）

真机 199 秒木桩里歌轴整体后移：军神唱了 46 秒（应 34），周期里的下一首因此晚起 12 秒。原因是**到点要不要唱被交给了 L2 的 `Song` 位**——它是近零边距的抛硬币（权重 bias 量级 ±0.01），真机相位一乱就恒为 0；而切歌门（`BardSongCutGate`）只回答"还没到点"，回答不了"到点要唱"。

落地：`src/AEAssist.ACR.BardAI/Decision/GreedyCandidates.cs` 在 `DirectiveApplier.Judge` 之后加一条——动作是换歌、且切歌门已放行（= 周期里的下一首且已到点）时，把它升成 `Fire`，即使 L2 位是 `Skip`：

```csharp
var scheduledSong = BardSongCycle.TryTargetSong(in spec, out _)
    && BardSongCutGate.ShouldOffer(in state, spec);
if (verdict is BardDirectiveVerdict.Skip && !scheduledSong) continue;
var isFire = verdict is BardDirectiveVerdict.Fire || scheduledSong;
```

为什么这是"去掉一条决策"而不是"加一条策略"：歌长、切点、下一首全是固定周期（43 / 43 / 34 秒，`BardSongCycle` 已在注释里论证过），没有任何状态相关性需要学习。位表管的是"要不要开爆发/截 DoT"这类状态相关判断。

读数（150 秒 trainer 木桩，`trace`）：

| 指标 | 修复前 | 修复后 |
|---|---|---|
| free 威力 | 30 900 | **31 320** |
| buff 覆盖伤害 | 31.4 % | **33.0 %** |
| GCD | 63 | 63 |
| 五场参考集聚合 | 29 274.61 | **29 664.18** |

门禁：
- `test/AEAssist4.CombatRoutine.Tests/Bard/BardSongScheduleTests.cs` 两条。`TheSongCycleKeepsItsFixedCutTimes` 钉切点（贤者 40–46 s、军神 83–89 s、第二次放浪神 116–123 s、军神段 31–37 s）；`TheCycleStillTurnsWithEveryDirectiveBitOff` 用 `BardPolicyOptions { Net = DirectiveNet.Zero }` 把整个 L2 关掉跑同一场——把上面那条改动临时改成 `false &&` 后该测试立刻红（`wanderers-minuet: 1 casts`），所以它真的守着这条修复，而不是巧合。
- 选择套件的判据已改为对 `config/fflogs-top20.json`（国服 FFLogs top-20 重放）的每 120 秒威力，
  不再维护自建聚合分基线（2026-11-10）。

## 已落地的第四条修复（2026-11-08）：歌轴周期改由爆发窗间隔推

第三条把"到点即唱"从 L2 手里拿回来，但切点仍然写死在"120 秒复唱周期"上：`BardSongCycle` 的三段是 `43 / 43 / 34`，理由是"三首歌复唱都是 120 秒、合计 135 秒 > 120 秒"。这个理由只在**爆发每 120 秒一次**时成立。用户 2026-11-08 指出：

> 除了 43 秒硬切到下一首之外，假设某个副本第二轮是第 130 秒才进入爆发，那歌轴就是 43-43-44；如果第二轮循环是第 140 秒才开始，那歌轴就是 45-45-45，还会有几秒的空窗期。而且放浪神→贤者→军神这个顺序其实算是先验知识，这只是因为当前版本机制原因。

落地：

- `BardSongCycle.LayoutFor(cycleMs)` 取代三个固定常量：起点是"两首团辅歌各让出 2 秒"，军神吃掉剩余；军神 > 45 秒时先把两首团辅歌往 45 拉（余数给贤者），三首都满还有剩就是 `GapMs`（用户说的空窗）；周期太短则压两首团辅歌给军神保底。`cycleMs = 0` 逐位退回旧的 43/43/34。
- `BardSongCycle.TryCycleFromBurstWindows(windows, nowMs, out cycleMs)`：只看 `TimelineBurstMode.Allowed`，用"最近一个已开始的起点 → 下一个未开始的起点"当周期；缺任意一头、或间隔落在 90–200 秒之外（多半是漏了一条爆发窗）都不采用。
- `BardStateProjector` 把结果写进 `PlannerState.BurstCycleMs`（默认 0 = 不知道）；`BardSongCutGate` / `BardPitchPerfectGate` / `BardHeartbreakGate` 都改成读这个值。
- **顺序是版本先验**：`BardSongCycle.Next` 的注释写明"放浪神 → 贤者 → 军神"只在当前版本成立（放浪神给爆发窗本体、贤者诗心换碎心箭减复唱、军神 4%/层加速），换版本要按新的歌价值表重算顺序与三段时长，不能照抄 43/43/34。

读数（`eval --suite=selection`，只有 lindwurm 带时间轴爆发窗，起点 1 000 / 122 200 / 242 400 / 363 300 ⇒ 间隔约 121.2 秒）：

| 场景 | 修复前 | 修复后 |
|---|---:|---:|
| free / burst-locked / dot-locked / banned | 42 979 / 23 843 / 27 806 / 23 899 | **逐位不变**（没有时间轴） |
| lindwurm | 105 092 | 104 639 |
| 聚合 | 29 664.18 | **29 632.03（−0.11 %）** |

`fflogs-benchmark` 的 m4s1 仍 1.039（`policy=80 360` vs 80 315，四舍五入到同一位）。

门禁：`test/AEAssist4.CombatRoutine.Tests/Bard/BardSongCycleLayoutTests.cs` 四条——120/130/140/150 秒的布局与空窗、周期变长时提前量收缩（军神 11 s → 1 s → 0）、时间轴爆发窗推周期（含 `Forbidden` 不算起点、缺下一头不编、离谱间隔拒绝）、投影层把 130 秒写进 `state.BurstCycleMs` 且无轴时为 0。

一个未做的取舍：lindwurm 的 −0.11 % 是"跟着 121.2 秒的副本周期排"与"按 120 秒排"的差。前者按用户要求正确，后者在 378 秒的轴上更贴合参考窗口；如果以后要消掉这 453 点，做法是让 `GapMs` 去吃掉这点对不上（例如把周期对齐到 100 ms 网格再取整），而不是退回固定 43/43/34。


**下一步**：`--ai-run` 23 420（`party=93 854`，与 93 857 的差是歌窗位移的正常抖动）。真机需复测两件事：团辅是否出现、军神段是否收回到 34 秒。

## 已落地的第五条修复（2026-11-08 真机复测）：DoT 3 秒地板 + 三 buff 窗内重拍 + 终局爆发

真机 150 秒木桩（`Output/Release/AEAssist4/Log/Log-2026110810.log`）暴露三件事，逐条对应到判据：

1. **DoT 在爆发窗里到期、被拆成两个 GCD 重铺**（`stormbite` 10:01:15.02 + `caustic-bite` 10:01:17.44）。
   `BardSafetyPolicy.MustRefresh` 原来只在军神段（`Army's Muse`）和"最后一件 buff 剩 ≤ 2 秒"时强制，
   而这一场的三件 buff 是 10:01:05.08 / 07.19 / 07.86，DoT 在 10:01:10 到期——窗头根本没人管。
   现在加 **① 任何歌：最短那条 ≤ `max(safetyMs, 3 000)` 就强制伶牙俐齿**（掉一条 = 两个 GCD，
   提前一跳只亏 60~75 威力），另加 **`MustRefreshInBurstWindow`**：两条 DoT 都在、三件 buff 同时在场、
   且此刻倍率 ≥ 已有快照 × `BardDotValuation.RefreshRatioThreshold`（1.216）时，窗一开就重拍一次。
    （注 2026-11-08：`MustRefreshInBurstWindow` 已删，窗头重拍改由 L1/L2 收益判；保留本段作历史分析。）
   free 150 秒的读数：`dot=100.0%`，伶牙俐齿落在 `42.6 / 85.1 / 127.9 s`（都在窗内），objective 42 979 → 43 409。
2. **绝峰箭 46 秒那一发**（爆发窗外）：`BardApexGate` 原来只被内核调用，生产 `GreedyCandidates`
   从来没接它。现在接到生产候选域，但**只保留 ≥ 80 灵魂之声**这条；"窗外一律憋着"撤掉了——
   五场复测里它是净负（free +430，dot-locked −699，lindwurm −515，聚合 −38），原因是灵魂之声会封顶。
   接入后五场读数与基线逐位相同（29 642.31），说明这条门槛只在真机低灵魂之声时起作用。
3. **终局爆发**（用户第 4 条）：`src/AEAssist.ACR.BardAI/Bard/BardFinalBurst.cs` 每帧算
   `InFinalBurst`——主目标预计剩余寿命 ≤ **7 秒**（读不到寿命时退回血量 ≤ 10 %）。进了这个状态，
   绝峰箭不再等 80 门槛（攒着就带进棺材），`MustRefresh` 也不再为 DoT 花 GCD。
   **多首领副本**的护栏是 `BardState.FinalEncounter`：`false` 一律不进终局爆发（前面几场首领死亡时不算），
   `null`（没有轴/轴没声明）才用目标推断。宿主将来能明确说"这是最后一场"时只填这个字段。
   判据矩阵在 `test/AEAssist4.CombatRoutine.Tests/Bard/BardFinalBurstTests.cs`（6 条）。

   窗口大小的来历（用户 2026-11-08 二次反馈，原话：*"最终爆发就是非常急切的情况，需要尽快倾泻资源，
   比如 apex 来不及等 80，有正收益就打，所以 7 秒才合理，超过 7 秒的正常爆发期根本不管"*）：
   - **7 秒是急救，不是规划窗**。它要回答的只有"这一发绝峰箭/返场余音还落不落得地"，
     不是"这次爆发怎么排"。8 秒及以上一律按正常循环打，绝峰箭照旧等 80、DoT 照旧按规则续。
   - 早先试过 20 秒、30 秒（把整个爆发包的时长当窗口），方向是错的：那等于给"正常爆发期"套一层
     紧急逻辑，把攒资源的判据提前放宽，收益反而被 DoT 重拍与低层数绝峰箭抵消。
   - 预测来自 `TargetLifeEstimator`：时间轴 `despawn` 与 HP 速率两条证据取更早的；HP 速率本身算**两档**——
     最近 10 秒（稳）与最近 `RecentHealthWindowMs = 4_000`（爆发期掉血快一个量级）——**也取更早的**。
     10 秒平均单独用会把"还有 40 秒"算得过于乐观，预测只许更保守。
     `BardObservation.EstimateTargetLife` 每帧把两档样本一起喂进去，真机没有轴也能用。
   - 木桩读数不受影响（假人 100 万血、预测寿命远超窗口）：free / `dot=100.0 %`、五场聚合不变；
     `BardActionCoverageTests` 的四个团辅覆盖率不变。


FFLogs 对照（m4s1 参考集 10 份、389 秒）：`iron-jaws` 96 次里 **39 %** 落在某次 RS 后 25 秒内，
`apex-arrow` 62 次（6.2 次/场）里 **47 %** 落在 RS 后 25 秒内——顶配玩家也在窗外打绝峰箭，
这支持"不要用硬门把窗外的绝峰箭全憋住"。

## 已落地的第六条修复（2026-11-08 真机复测）：起手双团辅对齐 + 爆发药

真机复测反馈（原话要点）：*"开场的轴 双 buff 的对齐做的不是很好，常规默认应该是第 3 个 GCD 窗口内
连着开双 buff，猛者在更前面一个窗口；同时要能算第 2 / 第 4 个 GCD 窗口开双 buff"*、*"引入爆发药"*。

1. **起手窗口表**（`src/AEAssist.ACR.BardAI/Bard/BardOpeners.cs`）。硬约束写进类注释：
   **猛者永远在双团辅的前一个 GCD 窗口**（20 秒自身增伤要包住 15 秒的双团辅；反过来会丢掉双团辅
   最早两拍的覆盖）。默认仍是 `3g100`（第 3 个 GCD 开双团辅）；`2g100` 重排成
   "GCD1 猛者 → GCD2 战斗之声 + 光明神"；新增 `4g100`（GCD3 猛者 → GCD4 双团辅），用于前两拍
   被机制打断、或要把爆发压到更后面的场合。三张表都带"药在团辅之后"的拍子。
2. **爆发药**（`src/AEAssist.ACR.BardAI/Bard/BardPotionRule.cs`）。判据只有四条：玩家活着、
   药已配置（宿主 `ResolvedId` 非空即"配了"）、身上没有药效、**战斗之声与光明神都已落地**
   且战斗之声剩余 ≥ 10 秒。第三条是关键：双团辅那一格只有两个插槽，药抢一个就把光明神推到下一个
   GCD，对齐立刻散掉——实测正是这个形状（`BV 3 200 → potion 3 800 → RF 5 900`）。
   药因此不进候选域（`BardTwoLayerResolver` 在 `ResolveOgcd` 里直接交出 `IntentBuild.Potion`），
   也不占 `LastOgcd`/`HasOgcd`；戒断 `2 000 ms` 防同一格连发。
   没有配置药时整条规则是死的（`IsConfigured` 认宿主解析出的 `ResolvedId`），不影响任何既有读数。
3. **药接进来的实测**（trainer `trace`，free 150 秒）：`objective 42 979 → 43 391`，
   `potency 31 320 → 30 835`（直伤段少了：药占了两个编织槽，但 `adjusted` 30 835 → 31 875、
   `partyBuff` 涨到 5 621）；五场聚合 29 642.31 → **29 923.27**（每场一次 30 秒 10 % 覆盖）。
   真机应看到的时间轴（`--opener=none`，30 秒）：`stormbite 100 / WM 700 / RS 1 300 /
   caustic 2 600 / BV 3 200 / RF 3 800 / encore 5 100 / potion 5 700`。
4. **只留三套**（用户 2026-11-08 第二次要求）：`2g100` / `3g100` / `4g100`；`1g100`、`3g7080`、
   `5g70`、`fr100` 已删（类型、设置项、i18n、CLI、起手条数断言同步改）。
5. **猛者的落点与覆盖**（`artifacts/fflogs/reference-101`，20 份 top-aDPS 序列实测）：
   - 起手那一发猛者相对前一个 GCD 的偏移是 `711 / 846 / 1 071 / 1 122 / 1 293 / 1 339 / 1 381×4 /
     1 427 / 1 430 / 1 470 / 1 513 / 1 600 / 1 739` 毫秒——**3/4 落在 GCD 后半段**（第一个插槽 ≈ 0.6–0.8 秒、
     第二个 ≈ 1.3–1.6 秒），中位数 ≈ 1.4 秒；我们的起手文案写 `SecondHalf`，实测落在 **1 200 ms**
     （调度器按"这一格还剩几个插槽"取整），落在同一带里。
   - 猛者 20 秒里罩住的 GCD 数：**20/20 份起手都是 8 个**；全部 100 次猛者里 9 个的占 38 %、
     8 个的占 59 %——9 个只出现在 GCD ≈ 2.2 秒的段（军神 4 层急速），不是"开得更早"能换来的：
     2.5 秒 GCD 下 20 秒物理上只装得下 8 个。回归钉在
     `test/AEAssist4.CombatRoutine.Tests/Bard/BardRagingStrikesCoverageTests.cs`（落点 ≥ 1 100 ms、
     窗口内 ≥ 8 个 GCD）。
   - 爆发药相对起手猛者的偏移：多数是 **−0.7 秒左右**（同一个 GCD 的第一个插槽，猛者占第二个），
     少数是前一个 GCD（−2.5 秒）；第二瓶药按 270 秒复唱落在 114 秒后（与猛者无关）。所以序列里
     药排在猛者同格或前一格都成立，我们选前者（`3g100`/`4g100`）。
6. **终局爆发的兜底血量按队伍人数缩放**（用户 2026-11-08）：单人 15 %、4 人 6 %、8 人 2 %
   （中间档 2→12、3→9、5→5、6→4、7→3；9 人及以上按 2 %）。同一个"还剩 7 秒"折成血量比例取决于
   队伍 DPS——8 人队的输出约是 4 人队的 3 倍。实现为 `BardFinalBurst.FallbackHpPercentFor(int)`，
   队伍人数来自 `BardState.PartySize`（`1 + frame.Party.Length`）。只在**读不到剩余寿命**时才用。

## 已试并回退（有读数，别重复踩）

| 尝试 | 读数 | 结论 |
|---|---|---|
| 相位特征换 `TimelineElapsedMs` | 开场返场余音 11.5 s → 12.6 s，`BardAiOpenerCadenceTests` 红 | 时间轴时基带开场余量，不能当战斗时钟；改用 `facts.ElapsedMs` 后不红（见第二条修复） |
| 排序去掉全部存量项（`BARD_ORACLE_NO_STOCK=1`） | 威力 17 210 → 17 345、GCD 47 → 55，但 `buffDmg` 26.2 % → 13.2 %、oGCD 24 → 16 | 存量项不能整块删：它换来的正是 buff 覆盖。要换的是"存量项的系数/形式"（浅层 rollout），不是"有没有存量项" |
| 车道闸移到就绪判定之后 | 威力 → 16 840，`delayed` 15 → 56 | 闸必须在读队头之前：排队队头会把通道一直顶在"等一下"，而车道在等的时候是能给别人用的 |
| 绝峰箭"窗外一律不交"（2026-11-08 重测） | free 43 159（`dot` 掉到 95.1 %）、dot-locked 27 107（−699）、lindwurm 104 124（−515）、聚合 29 593.80（−38） | 灵魂之声会封顶，窗外憋着等于扔诗心；只保留 ≥ 80 门槛（见第五条修复） |

## Phase 4 回归：三场真实日志重放（2026-11-08 本机，同日 A/B）

命令（同一份参考序列、同一份入包权重，只切"本轮三条修复"开/关）：

```
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fflogs-benchmark \
  --in=artifacts/fflogs/reference-m3s|reference-lindwurm-104|reference-lindwurm-105 --allow-research
```

关 = `GreedyCandidates.cs` + `BardExpectedGain.cs` 回到 HEAD（歌轴到点即唱与 DoT 续期同时关闭）。`simPriced` 分母两次相同，所以差值全在策略侧。

| 场（parses） | 关闭三条修复 ai ratio | 打开 ai ratio | Δ | submission | DoT 覆盖 |
|---|---:|---:|---:|---:|---:|
| m3s 霸王（1） | 1.032 | **1.052** | +0.020 | 94.6 % | 96.7 % |
| m4s1 Lindwurm 104（10） | 1.006 | **1.039** | +0.033 | 97.9 % | 96.6 % |
| m4s2 Lindwurm II 105（12） | 1.024 | **1.053** | +0.029 | 95.3 % | 97.3 % |

结论：三条修复在真实日志重放上也是**净正向**（+0.02…+0.03），不是只在木桩上好看。

两点口径说明：

1. 这三场的绝对值和 `readings.md` 的 2026-11-07 读数（1.057 / 1.055 / 1.060）不重合，**当天那份基线今天复现不出来**（关掉本轮修复也只有 1.006–1.032）；差值来源未定（参考序列、排程或此间其它提交），本轮只认同日 A/B，不据此改写 `readings.md`。
2. `fidelity --set=reference` 仍然 `gate pass`，replay ledger 闭合；`m4s1` 的 `dot=96.6 %` 是"世界重放里 DoT 窗口"的口径，与木桩的 `dotUptime=100 %` 不是同一把尺。

## 与后续阶段的关系

- **Phase 2 的锚点不是束搜索 oracle，而是手写 ACR**（`HandwrittenBardRotation`，31 720）。束搜索 17 280、优先级脚本 13 745 都低于生产，只能当反例（缺口 0–5）。
- Phase 3（L2 重构 + 重训）的模仿标签取手写 ACR 的逐槽决策；束搜索的轨迹在缺口 1、2 修好前不应作为训练目标。
- 歌轴已从 L2 的职责里移出（第三条修复）：周期固定，`BardDirective` 的 `Song` 位在 Phase 3 可以退役，`BitCount` 10 → 9 或把位留给"团辅包"三件。
