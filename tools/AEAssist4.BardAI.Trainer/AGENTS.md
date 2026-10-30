# AEAssist4.BardAI.Trainer — 离线训练与评估

不开游戏与窗口：把 `SimulatedCombatWorld` 与 Core 的生产调度器（`CombatScheduler` + `CombatFramePublisher`）接起来，补一个 `IActionExecutionHost`；产物是 JSON。排两条决策 lane；起手 plan 由 `--opener=` 选（`none` = 交给策略）。`net10.0-windows`，输出 `Output/Tools/BardAI.Trainer/`，引用 Core + Simulation + BardAI，不引用 Simulator 工程。

训练器铺“开打那一刻”并声明起手 plan；`--ai-run` 铺“战斗中途”（历史非空 → 起手不触发），两边读数不逐位相同。

## 目录

- `Commands/` — 按命令域拆的 static 类 + `CliOptions`：每个命令一个类（`EvalCommand` / `BenchmarkCommand` / `EpisodeCommands` / `TrainCommand` / `KpiCommand` / `ReferenceKpiCommand` / `ThresholdsCommand` / `CeilingCommand` / `StructureCommand` / `DecisionsCommand`），共享的 episode 评估与权重装载各归一处（`EpisodeEvaluation` / `GenomeLoader` / `Stats`），路径规则共用 `RepositoryPath`，A7 的阈值读取 / `config/` 发现在 `KpiGateThresholdsFile`；`Program` 只留 `Main`/分发/`Help`。（`PriceCommand` / `UtilityCommand` 随 D3/D4 研究臂在 R4.3 删除。）
- `Benchmark/` — FFLogs 重放（`FflogsReplay`）、`PricingRatios`、`RecordedCastsBasePotency`、`ProcScript*`、`SequenceRotationHost`；只做重放，不进 fitness。旧的 `intent-match` / `window-order` / `dot-timing` / `buff-coverage` 实验类已在 X2 删除。**`ProcScriptDeriver` 的武器技能序号是"记录里第几发 GCD"，世界的是"成功提交了几发"**——两者在重放漏发时就会错开，之后每个鹰眼序号整体前移一位。`FidelityFightRunner.AlignProcScript` 为此重放最多 3 轮（`Derive(actions, acceptedPrefix)`）；前缀长度必须是"记录 GCD 数 + 1"，少一项当场抛，因为错位的症状是"某几发 proc 动作莫名其妙打不出去"、不会红。**收敛判据必须比序号集合（`IsSameProcScript`），不能比 `ScriptedGrantCount`**：对齐改的是序号，而 12 格回看会把计数补回同一个数，比数量会让对齐在**最常见的情况下**直接返回对齐前那份脚本——实测 m1s 只差 1 发 `cast`（7 348 → 7 349）与 1 条 `3861`（307 → 308），没有东西会红。`TheAlignmentConvergenceComparesOrdinalsNotGrantCounts`（在 `test/AEAssist4.BardAI.Fidelity/DirectWorldReplayTests.cs`）钉这个形状。**不要改成"用日志 `applybuff` 起边锚定鹰眼"**：那条路试过**三次**并全部撤回：`OrdinalBefore` 两版把 `7409` 未匹配从 150 翻到 317/328，把起边锚到最近 proc 源那一版是 151 且 `3861` 从 308 掉到 298 条（[negative-results.md](../../docs/ai-acr/negative-results.md) §19、§19.4）。**R1.4 最后走通的不是"把起边锚到某处"，而是换键**：`DeriveHawksEyePerAction` 用 `(动作 id, 这个动作自己的第几次成功提交)` 声明逐发，世界侧对应 `SimulatedProcScript.HawksEyeAfterActionUse` + `SimulatedCombatWorld.Effects.ProcAllows` 的逐发分支。这个键不受"重放漏了一发**别的**动作"影响（旧的全程序号会整体前移一位）。两点别搞反：① 序号必须按动作分开数，数全局第几发 GCD 会退回老毛病（第一版就是这么写的，三场读数全线下滑：lindwurm 5274、m1s 7379、m2s 6925）；② 给了 `acceptedGcdIndices` 时只数世界**真的接受**的那些，口径与 `useOrdinal = _usedActionCounts[slot] + 1` 一致，按记录数会让同动作的序号前移（m1s 的 `3861` `startDeltaP50Ms = 0` 而 `P90 = 4 903 ms` 就是这个指纹）。实测三场 cast-recall 94.7/94.1/91.1 % → **95.4/95.4/92.4 %**、`3861` 280/308/308 → **442/539/508**；消融（逐发分支短路成 `false`）逐位回到基线。`TheHawksEyeSeamCountsEachActionOnItsOwnAndHonoursTheAcceptedSubset`（`FidelityGateTests`）钉这三条性质，变异成 `var ordinal = nextGcd;` 会报 `Expected: [1, 2, 3] / Actual: [1, 3, 5]`。原先那句"日志时刻换算出的序号常落在没有 proc 声明的动作上"**是错的**：946 段锚点按动作分布恰好是 `{16495×784, 3560×81, 7406×32, 25783×28, 7407×21}`，正是满级全部五个 `Proc: HawksEye` 声明源，一个都不在外面。`HawksEyeLookbackGcds = 12` 的回看窗口是在给世界**多个可挂点**，不是多给运气——看着像冗余，实际是必需（关掉它 recall 掉到 91.5 %、`7409` 未匹配涨到 335；放宽到 24 格能拿 0.3 个点 recall，但 `3861` 区间准确率同时从 32.5 % 掉到 30.1 %，是拿区间保真换 recall）。
- `Ceiling/` — D0 一步改进：`CeilingSequential`（顺序贪心 D0 / 子样 16 槽 D0b）、`CeilingHarness`（基线与上界臂、空值自检、并行）、`CeilingArithmetic`（子样 / 120 秒折算 / 门）、`CeilingReport`（`brd-ceiling-v1`）；`eval ceiling` 消费，只读、不改策略与世界。
- `Interventions/` — 只留候选观测面快照（`GcdCandidateSnapshot`）与 D0 的强制决策接缝（`ForcedDecisionPlan`，默认不构造）。W1/E2 的窗内序号强制与时段禁用钩子已在 X2 删除。
- `Dataset/` — 参考循环行形状与 v2 导入共用的死亡/停手类型。
- `DeathRecovery/` — P2.5 `death-recovery` 矩阵：boss × 死亡时刻 × 目标数的死亡场 + 同窗无死亡基线，门与 `report.md` / `report.json`。
- `Episode/` — episode 分区、套件、轨迹、配对统计；`EpisodePolicyOptions` 是 `EpisodeOptions` → `BardPolicyOptions` 的唯一映射；`LeadTimeAnalyzer` / `LeadTimeReport` 是 B4 的纯函数分析器与报告值；`TrainingPerturbation`（C5）是训练侧扰动的纯值：`(seed, 场景)` → 五项固定偏移，**评估路径不构造它**。队友 buff **没有**按副本的相位源：世界对每一场都用同一份 `SimulatedPartySpec.Default`（爆发期第 5–25 秒 ×1.15），C3 的逐 parse 分位装载器已于 2026-10-26 删除。
- `Export/` — `PolicyBundle`、`CsvTable`（RFC 4180）与候选 schema 哈希。
- `Fflogs/` — v2（OAuth + GraphQL）网络通道；`fflogs-v2-schedule` 草稿。
- `Kpi/` — 五原则 KPI：只读采样环与计算器（`BardKpiCalculator`、`BardKpiJson`、`BardKpiTable`）；`eval kpi` 消费，不改决策/读数。
- `Kpi/Reference/` — 参考侧 KPI：v2 事件 + 重放铺同一个 `BardKpiInput`；事件流只由 `BardReferenceKpiFactReader` 读，`eval kpi-reference` 消费。
- `Kpi/Thresholds/` — A6 相对门槛：`BardThresholdsCalculator`（汇总 → `brd-thresholds-v1`）+ `BardThresholdsJudge`（判定粒度 / 不可比动作表）+ `BardBootstrap` / `BardDeterministicRandom`（逐份值重采样的确定性 CI）；`eval kpi-thresholds` 消费。
- `Kpi/Gate/` — A7 KPI 门（只读判定）：`BardKpiGate`（纯函数：报告 × 门槛 → 逐行 pass/regression/skip/missing）+ `BardKpiGateReport` / `BardKpiGateRow` / `BardKpiGateScenario` / `BardKpiGateThresholds`；`eval kpi --thresholds` 消费，不读世界、不读文件。
- `OgcdLoss/` — P4 `ogcd-loss`：跑默认臂、统计 `SecondOgcd` 的计划/兑现/替换/丢失与逐动作分桶，写 `report.md`/`report.json`。**`BardOgcdCommitDiagnostics` 也在这里**——包内只留 `IBardOgcdCommitObserver` 接缝与一个恒 `null` 的挂点；记账口径未改。
- `Facts/` — B6 事件级保真度：`FidelityCommand`（`fidelity` 子命令）+ `FidelityFightRunner` / `FidelityMeasurement` / `FidelityLogData` / `FidelityLogEvents` / `FidelityThresholds` / `DirectWorldReplay` / `FidelityRotationHost` / `ProcScriptDeriver`；只读参考侧日志、直接驱动世界，写 `artifacts/reports/fidelity/`。阈值是实测棘轮，口径见 `docs/contracts/brd-fidelity-v1.md`。**`FidelityLogData` 有三份状态清单，别合并**：`GateBuffStatuses`（棘轮用，冻结 141+三首歌——分母一改历史阈值就不可比）、`CertifiedBuffStatuses`（认证用，从技能表 `AppliedStatuses` 且 `Side == Self` 推全部自身 buff）、`ExcludedBuffStatuses`（只有药 49，道具施法不在重放路径里）。`IsModelledBuff` 读的是**认证**那份；日志侧读取器与世界侧过滤共用它，所以"要不要进门"必须由报告层决定，不能混进这里。
  **直伤与 DoT 的 `SourceId` 不在同一个空间，别在世界里伪造**：`DiagnosticDamageEvent.SourceId` 对直伤记**动作 id**（它就是日志 `ability.guid`），对 DoT 记**状态 id 本身**（`1_200`/`1_201`）——世界状态机以状态 id 为键，`FidelityFightRunner.WorldDotTicks` 的 `IsDot(SourceId)` 也靠它。
  **整场汇总必须保住三张未配对表，不能只累加数量**：`FidelityFightRunner` 曾把逐 parse 的 `.Count` 加进三个 `int`、构造整场的 `StrictMatch` 时又填字面量 `[]`，于是 `unmatchedLog` / `unmatchedWorld` / `excluded` **恒为 0**（实测应为 297/464/424、464/136/42、679/305/53）。判据是加法恒等式 `matched + unmatchedLog == logTotal`、`matched + unmatchedWorld == worldTotal`；`FidelityGateTests.TheFightSummaryKeepsTheUnmatchedEventsItCounts` 钉住它，**夹具必须真的留下一发配不上的世界事件**（前两版合成夹具逐条复现，把列表换回 `[]` 照样绿）。日志侧 DoT 伤害的 `ability.guid` 是 `1_000_000 + statusId`，那一百万在 `FidelityMeasurement.DotStatusOf` 里补。配对**锚到 cast**（`DamageAnchorMs = 2_000`）而不是 `damage.timestamp`：后者比 `cast` 晚 533–1955 ms，直接比会把每一发都判成没对上（第一次读数 `56/7517` 就是这个假象）。
  **`DirectWorldReplay` 的排队重试要分 lane 取等待量**：GCD 等 `max(剩余 GCD, 复唱)`，oGCD 等 `max(动画锁, 复唱)`。两条 lane 共用一个 `max(剩余 GCD, 复唱)` 时，每个编织动作都在等 GCD 归零——而它本该插在 GCD 中间打；`max(1684, 25)` 越过 500 ms 重排队上限，整发被放弃。症状不是"打不出去"而是"晚了半秒"，报告里只表现成"没在 100 ms 内对上"。这条接错时三副本 recall 是 86.9 / 88.8 / 82.0 %，接对后 94.7 / 94.0 / 91.1 %。动画锁**不要**一起放宽（`TheAnimationLockStillBlocksAnOgcdEvenWithTheRelaxedWait` 钉住 600 ms 仍要等满），否则重放会允许真机做不到的连打。**反过来，也不要给 GCD 那一支补上动画锁**：被拒的绝峰箭确实是 `gcdLeft=0 cd=0 anim=321`（`max(0,0)=0` ⇒ 等 0 ms 直接放弃），看起来就是"漏了一项"，但补上之后 recall 从 94.1 % 掉到 91.9 %、`7409` 未匹配 149 → 172——因为动画锁被挡住是**世界已经漂到日志前面**的症状，`world.Advance(wait)` 会把整个世界的时钟往后推，后续每条记录都跟着晚。去掉多余的等待与补上多余的等待方向相反，[negative-results.md](../../docs/ai-acr/negative-results.md) §19.3 有读数。
- `Decisions/` — D1 决策点数据集 + D2 分层一致率/后悔：`DecisionReplayHost`（B6 重放 + 影子策略观察 + D2 的切换点续跑）、`DecisionDatasetRunner`（逐 parse 重放与对账）、`DecisionJson`（`brd-decisions-v1` 的 JSONL / summary）、`DecisionStrata`（窗内/窗外、单/双目标、停手前后、死亡/复活之后）、`DecisionRegret`（Q(human) vs Q(ours) 与分桶）；`eval decisions` 消费，只读，口径见 `docs/contracts/brd-decisions-v1.md`。
- `Structure/` — D6 结构参数：`StructureConfig` / `StructureGrid` / `StructureGridSet`（四个整数与写死网格）、`StructureGate`（门算术的纯函数：0.3 % 噪声线 / 配对下界 / 两侧劣化 ≤ 0.5 % / 单配置墙钟 ≤ 20 s）、`StructureSearch`（训练族 11 场 × 配对种子的两轮坐标搜索 + Selection / HeldOut 补查）、`StructureReport`（`brd-structure-v1` 的规范 JSON / Markdown，口径见 `docs/contracts/brd-structure-v1.md`）；`eval structure` 消费，只报告门、不决定退出码。

## 直属类型

`Program`、`TrainingWorld`、`BardEpisodeRunner`、`WorldFramePump`、`PolicyRotationHost`、`HandwrittenBardRotation`、`WorldExecutionHost`、`RepositoryRoot`、`DecisionTrace`、`TrainerRotation`、`EpisodeScenario`、`EpisodeScenarios`、`EpisodeResult`、`EpisodeOptions`、`EpisodeTrace`、`EpisodeSuiteResult`、`EvolutionStrategy`、`SigmaScale`。

## 不变量

1. profile 门：`TrainingWorld.Configure` / `Create` 先过 `Profile.RequireDeployable`；研究口径要 `--allow-research`；`tableHash` 不符不放行。
2. 确定性：同 seed 两跑逐位相同；世界不用 `Random`；episode 100ms 一步、同帧求值两次；每个候选一个实例。
3. 场景分区：`Training`（11 场轮换）/ `Selection`（5 场固定）/ `HeldOut`（mix5..8）/ `Death` / `TrainingWithDeaths`。`Selection` 是唯一跨代尺子；`mix5..8` 永不参与选优。
4. 目标：`ObjectiveValue = ExpectedDamage + PartyBuffDamage`，没有塑形项；聚合按 120 秒折算，权重 2:1:1:1 + 窗口场次 1.5。
5. 跨代比大小只用 `Selection()`；0.3% 以下不作结论；`--ruler` 配对 seed 只有 95% 下界 > 0 才换。
6. bundle 拒绝：候选空间哈希、构造期长度（`BardTuning.Count`）、显式哈希；字段顺序/动作序号/长度同批改。
7. plan 不走策略候选集；请求前先问 `BardAiRotationEntry.OpenerAllowedBy`。
8. 时间轴交给两处（世界 `SetSchedule` 与策略 `ToTimeline`）；`--no-timeline` 只拿掉策略输入。
9. 不在此引用 Simulator 工程；训练器不改包行为，只换基因组/开关。
10. **评估路径永不扰动**：`--perturb=<seed>` 只 `train` 收；`eval` / `eval kpi` / `run` / `trace` / `baseline` 传它一律退出码 2（不是静默忽略）。`EpisodeOptions.PerturbSeed` 默认 `null`，为 null 时 `BardEpisodeRunner.Run` 一行扰动代码都不走；`eval --suite=selection` 的 aggregate 29 092.31 是这条的回归读数（2026-10-30 R1.2 之前是 29 058.59，那次变化来自世界换了 proc 采样，不是尺子换了）。**D3 的 `--prices` 与 D4 的 `--utility` 已在 R4.3 随两条研究臂一起删除**（`BardPrices` 一族、`BardUtility` 一族、`Prices/`、`Utility/`、`eval prices`、`eval utility`、`Prices.g.cs`/`Utility.g.cs` 的写出），现在 CLI 不再接受这两个开关——传了按未知参数退出码 2；两条实验的读数与负结果留在 `docs/ai-acr/`。队友 buff 只有一份模型（世界 `SimulatedPartySpec.Default`：每 120 秒的 `[5 s, 25 s)` 段把玩家伤害 ×1.15，与职业无关），没有训练/评估两套相位，也没有按副本改写的开关。

## 命令与开关

```powershell
dotnet run --project tools/AEAssist4.BardAI.Trainer -- train --generations=200 --population=24 --opener=3g100 --runway=pull --out=artifacts/bard-ai/genome-plan.json
dotnet run --project tools/AEAssist4.BardAI.Trainer -- eval --weights=artifacts/bard-ai/genome-plan.json --suite=selection
dotnet run --project tools/AEAssist4.BardAI.Trainer -- eval --suite=selection --against=old.json
dotnet run --project tools/AEAssist4.BardAI.Trainer -- death-recovery --allow-research --out=artifacts/reports/death-recovery
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fidelity --fight=lindwurm
```

- `death-recovery`：默认矩阵 = 3 boss（lindwurm/m1s/m2s）× 死亡时刻 0/30/60/100/120/130/180/300 秒 × 1/2 目标；`--bosses=` / `--death-ms=8000`。每格死亡场 `[t, t+death-ms)` + 同 boss/目标数/时长的无死亡基线，复活后跑 125 秒；门 = 恢复在 120 秒预算内完成、`BurstJustOpened` 的 `reopenedBurst == 0`、`DeathCount == 1 && ResurrectionCount == 1`，任何失败格退出码 1；`recoveryGcds` 只作诊断。报告写到 `--out`（默认 `artifacts/reports/death-recovery`）。
- `ogcd-loss`：P4 只读探针。每 boss 跑一场默认臂，统计 `SecondOgcd` 的 planned/recovered/replaced/lost 与 damage/utility 两栏；`--bosses=` / `--targets=1|2`。默认 `OgcdPerSlot=2` 时 `planned` 应大于 0；报告写到 `--out`（默认 `artifacts/reports/ogcd-loss`），不改决策。
- `--suite=train|heldout|selection|reference|death`；`run` 另有 `--seeds=`、`--split=`、`--bootstrap`。`reference` 是 C4 的三副本参考集（`lindwurm`/`m1s`/`m2s`，场景名与 `fights[].fight` 同名，`killScale=1.00`、无控制/禁用/运气脚本、单目标），**只服务 A7 的 KPI 门**，不进 `Selection()`、不参与选优。**`eval --suite` 按场景并行**：`--threads` 默认核数、`--threads=1` 逐场串行；每场一份 `BardPolicy`，读数与串行逐位相同（只有墙钟变化，见 [performance.md](../../docs/ai-acr/performance.md)）。
- `--weights=path`：10 维 `BardTuning` 基因组（`ToWeights()` 顺序）；`GenomeLoader.LoadWeights` 只认这个长度，其它（含已删除的旧 388 维布局）一律抛。
- `--schedule=free|demo|immune|mix1..mix8|<boss轴id>`；`--rotation=handwritten` 是对照臂。
- `--window-plan=off|auto`（默认 auto）；`--song-plan=off|auto`（默认 auto）。
- `--kpi`：打开只读 KPI 采样（`EpisodeOptions.CollectKpi`，默认关；`EpisodeResult.KpiSamples`）。每帧一条 `BardKpiFrame` + 28 条动作行，同刻去重、容量 8192 帧；只采样、不参与决策，关掉时读数逐位不变。
- `--perturb=<seed>`（只 `train`，C5）：训练期世界扰动开关，默认关。`TrainingPerturbation.For(seed, 场景)` 用固定 SplitMix64 流（`BardDeterministicRandom`，种子 = seed × 场景名 ordinal FNV-1a，不用 `System.Random`）派生五项偏移：DoT 跳动相位 ±1.5 s、GCD 复唱 ±100 ms、队友支援窗起点 ±2 s、目标寿命 ±min(2 s, 5 % × 声明的 `despawnMs` 窗口)；提交延迟 ±100 ms 只生成、**不应用**（`BardPolicyOptions` 没有 decision lead 旋钮，100 ms 泵步长是生产时序）。同一代里所有候选共享同一组偏移；换 seed 或换场景就换偏移。评估侧永远走未扰动路径。
- **已删除的开关**：`--policy` / `--terminal-value` / `--ogcd-hold` / `--ogcd-commit` / `--plans` / `--gcd-arbitration` / `--dot-pricing` / `--legacy-pad` 一律抛 `NotSupportedException`（`--lookahead=greedy` 同样）；逐条见 [negative-results.md](../../docs/ai-acr/negative-results.md) §4/§11/§12。`--lookahead=beam` 仍接受（只为旧脚本不炸）。X2 另外删掉 `--windows` / `--arms` / `--beam` / `--candidates` / `--parses`（只服务已删除的实验命令），同样抛 `NotSupportedException`。C3 的 `--party-buffs` / `--party-buffs-quantile` 在 2026-10-26 随「队友 buff 统一建模」一起删除（见 [negative-results.md](../../docs/ai-acr/negative-results.md) §18）：队友 buff 只剩世界那一份固定窗口，没有按副本改写的输入。
- `--beam-depth=N` / `--beam-width=N`（默认 8/8）与 `--ogcd-per-slot=N` / `--gcd-branches=N`（默认 2/6，D6）：束搜索的四个结构整数。它们经 `EpisodeOptions` → `BardPolicyOptions` → `BardSearchSettings` 进入 `BardSequenceSearch`，**不给时读数与引入前逐位相同**（`eval --suite=selection` 仍是 29 092.31）。`--ruler=off|from:to`。
- `--fail-below=<score>`（只 `eval` 收）：报完分数之后判门，分数**严格小于**它 → 退出码 1（相等通过）；不给就仍恒 0。`eval` 判 average objective、`eval --suite=...` 判 aggregate objective；其它子命令传它会抛 `ArgumentException`（退出码 2）。
- `--lead-time` / `--lead-time-json=<path>`（只 `eval` 收）：B4 提交提前量表；默认落 `artifacts/reports/lead-time/<scope>.json`，不给时输出逐字节不变。分析器在 `Episode/LeadTimeAnalyzer.cs`（纯函数），`--ai-run` 本轮未接（真实管线无逐帧候选面）。
- `eval kpi [--json=path] [--tag=name] [--thresholds=<path>] [--fail-on-regression]`：强制 `CollectKpi`，跑选中场景，打印五原则表与未测清单；`--json` 落 `brd-kpi-v1` JSON。拒绝 `--rotation=handwritten` 与 `--fail-below`。`--thresholds` 只读比较（读 `brd-thresholds-v1`；不给路径时发现 `config/thresholds-*.json`，恰好一份才用），逐行打 `PASS` / `REGRESSION` / `SKIP` / `MISSING`，恒退出 0；`--fail-on-regression` 时任一回归退出 1。只有 scenario 名与 `fights[].fight` 同名才比，合成场景打 `no-reference`；**要判三个副本就配 `--suite=reference`**（`lindwurm`/`m1s`/`m2s`，各吃到自己的门槛行），`--suite=selection` 只有 `lindwurm` 一场，其余仍是 `no-reference`；硬项 `control-violations > 0` / `dot-uptime < 0.95`（`DotBlocked` 场次除外）在任何场景都判、逐副本各一行。只读阶段 CI 不带这个 flag（B6 之后才转判红）。
- `eval kpi-reference [--sets=a,b,c] [--out=…] [--json=path] [--limit=N] [--require-full]`：参考侧同一套 KPI（v2 事件 + 重放，不建世界；缓存要过序列身份校验 ≥99%）。逐份 `<out>/<set>/kpi-<code>-f<fight>.json` + 汇总 JSON；缺数据逐条报原因（不补 0），有缺失且 `--require-full` → 退出码 1、某集 measured=0 → 2。口径见 `brd-kpi-v1.md` 的「参考侧输入（A5）」。
- `eval kpi-thresholds --summary=<path> --version=7.5 --generated-on=YYYY-MM-DD [--sets=a,b,c] [--fight-map=set=fight,…] [--out=…] [--config-out=…] [--against=<old summary|old thresholds>]`：把参考侧汇总（version 2，带逐份 `values`）折成相对门槛 `brd-thresholds-v1`（`R`、`n`、95 % bootstrap CI、`judge` / `status`）。`n ≥ 10` 才出线，掩码 / 不适用 / 只报各写状态、不补 0；`--generated-on` 必填且不读墙钟，同输入两跑逐字节相同；同一段文本写 `--out` 与 `--config-out`（后者进 git，A7 的 CI 只读）。`--against` 只打控制台。字段与刷新流程见 `docs/contracts/brd-thresholds-v1.md`。
- `eval ceiling --generated-on=YYYY-MM-DD [--fights=free,lindwurm] [--decisions=N] [--subsample=0.25] [--workers=N] [--out=artifacts/reports/ceiling] [--weights=path]`：D0 一步改进（`brd-ceiling-v1`）。**真 D0 = 顺序贪心策略**：沿当前轨迹的每个决策点，用生产策略续跑评估每个候选（`Q(s,a)` = 收场 `ExpectedDamage + PartyBuffDamage`），应用 argmax，推进到下一帧再评估；增益 = 整条贪心 episode 对基线。`D0b` 同一算法、每 `stride` 帧用 16 槽续跑评估，`D0b − D0` 比两条整条 episode。报告另留 `D0SumOfAdvantages`（每帧独立对同一基线比再求和）——那些差不可相加，只作上界、不进 gate。候选 = 策略自己的 ready GCD 候选面（`GcdCandidateSnapshot`，上限 20，顺序确定）；oGCD 留在生产策略的续跑里（包不暴露逐帧 oGCD 选项表，且本轮不改包）。combined 用 `EpisodeSuite.Aggregate` 的 120 秒折算公式与 Selection 权重（free 2.0 / lindwurm 1.5）。gate 只报告、不决定退出码：sequential combined D0 ≥ +0.3 % 且顺序 episode 的 dotUptime ≥ 95 % 且 ControlViolations = 0。`--out` 是目录（写 `ceiling.json` + `ceiling.md`）。
- `eval structure --generated-on=YYYY-MM-DD [--seeds=0:1] [--workers=N] [--out=artifacts/reports/structure] [--weights=path] [--beam-depth=N] [--beam-width=N] [--ogcd-per-slot=N] [--gcd-branches=N]`：D6 结构参数的**坐标搜索 × 2 轮**（`brd-structure-v1`，口径见 [brd-structure-v1.md](../../docs/contracts/brd-structure-v1.md)）。网格写死 depth `4/6/8/10/12`、width `4/8/12/16`、ogcdPerSlot `1/2/3`、gcdBranches `4/6/8`；每个候选在训练族 11 场 × `--seeds` 个配对代上与现任**同场**求值，配对差值给 95 % bootstrap 下界。坐标胜者要同时满足训练相对增益 > 0.3 %、配对下界 > 0、单配置墙钟 ≤ 20 s，并且 Selection / HeldOut（mix5..8）两轴劣化都 ≤ 0.5 %。起始值 = 命令行四个整数（默认 8/8/2/6）。两轮四坐标全部落在噪声线内 ⇒ 报告 `stopReason=frozen-noise` 并写「不再搜」，否则冻结现值或给出新配置。产物 `structure.json` + `structure.md`；门只报告、不决定退出码（与 `eval ceiling` 同）。`--generated-on` 必填且不读墙钟；`wallClockMs` 是唯一不逐位可复现的字段。默认 `--seeds=0:1`（11 场一代；20 秒/配置预算只容得下一代——`0:3` 会把样本翻三倍，depth=12 实测约 34 秒，撞墙钟门），未给 `--workers` 时按满核（≤ 20）并行配对样本。
- `eval ceiling` 不消费 `--prices` / `--utility`——**这两个开关已在 R4.3 删除**，现在传它按未知参数退出码 2。


## 评估口径

- `eval` 报均值与 [最差..最好]；`Selection` 的 aggregate 是 120 秒折算后的加权分。
- 旧的 `intent-match` / `dot-timing` / `window-order` 命令已在 X2 删除（传命令名抛 `NotSupportedException`）；窗内一致率与顺序的读数由 `eval decisions` / `eval ceiling` / `fidelity` 接管。
- `fit-terminal-value` 已删除（S3b：V 实测 −3.01 %，`--lambda` 一并删除，传入抛 `NotSupportedException`）。
- 训练与评估的基因组是 10 维 `BardTuning`（`Prior` 等于改造前的硬编码常量）；388 维解码已删除（X1）。
- 训练日志跟 `--out` 走；`--allow-research` 才放行研究 profile。

## 验证

**计时相关的一律用 `-c Release`。** 同一份代码 Debug 比 Release 慢约 3.2 倍（`eval --suite=selection`：Debug 12.1 s / Release 3.6 s，i7-12700K），因为束搜索是纯标量热循环。两个配置写到**同一个** `Output/Tools/BardAI.Trainer/`，所以"最后一个 build 的配置"会覆盖前一个——跑长任务前先确认自己刚 build 的是 Release；见 [performance.md](../../docs/ai-acr/performance.md)。

```powershell
dotnet build tools/AEAssist4.BardAI.Trainer -c Release
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval --suite=selection `
  --allow-research
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval kpi --allow-research `
  --tag=a1 --json=artifacts/reports/kpi/a1.json
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval decisions `
  --sets=reference,reference-101,reference-102 --generated-on=2026-10-26 --verify --regret=8
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval structure `
  --generated-on=2026-10-26 --allow-research
```

现行参考：`docs/ai-acr/README.md`；上一份计划（已完成）：`docs/archive/plans/2026-10-26-bard-ai-structure-and-leftovers.md`。
