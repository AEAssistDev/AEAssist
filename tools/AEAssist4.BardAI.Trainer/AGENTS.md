# AEAssist4.BardAI.Trainer — 离线训练与评估

不开游戏与窗口：把 `SimulatedCombatWorld` 与 Core 的生产调度器（`CombatScheduler` + `CombatFramePublisher`）接起来，补一个 `IActionExecutionHost`；产物是 JSON。排两条决策 lane；起手 plan 由 `--opener=` 选（`none` = 交给策略）。`net10.0-windows`，输出 `Output/Tools/BardAI.Trainer/`，引用 Core + Simulation + BardAI，不引用 Simulator 工程。

训练器铺“开打那一刻”并声明起手 plan；`--ai-run` 铺“战斗中途”（历史非空 → 起手不触发），两边读数不逐位相同。

## 目录

- `Commands/` — 按命令域拆的 static 类 + `CliOptions`：每个命令一个类（`EvalCommand` / `BenchmarkCommand` / `EpisodeCommands` / `TrainCommand` / `KpiCommand` / `ReferenceKpiCommand` / `ThresholdsCommand` / `CeilingCommand` / `PriceCommand` / `UtilityCommand` / `StructureCommand` / `DecisionsCommand`），共享的 episode 评估与权重装载各归一处（`EpisodeEvaluation` / `GenomeLoader` / `Stats`），路径规则共用 `RepositoryPath`，A7 的阈值读取 / `config/` 发现在 `KpiGateThresholdsFile`；`Program` 只留 `Main`/分发/`Help`。
- `Benchmark/` — FFLogs 重放（`FflogsReplay`）、`PricingRatios`、`RecordedCastsBasePotency`、`ProcScript*`、`SequenceRotationHost`；只做重放，不进 fitness。旧的 `intent-match` / `window-order` / `dot-timing` / `buff-coverage` 实验类已在 X2 删除。
- `Ceiling/` — D0 一步改进：`CeilingSequential`（顺序贪心 D0 / 子样 16 槽 D0b）、`CeilingHarness`（基线与上界臂、空值自检、并行）、`CeilingArithmetic`（子样 / 120 秒折算 / 门）、`CeilingReport`（`brd-ceiling-v1`）；`eval ceiling` 消费，只读、不改策略与世界。
- `Interventions/` — 只留候选观测面快照（`GcdCandidateSnapshot`）与 D0 的强制决策接缝（`ForcedDecisionPlan`，默认不构造）。W1/E2 的窗内序号强制与时段禁用钩子已在 X2 删除。
- `Dataset/` — 参考循环行形状与 v2 导入共用的死亡/停手类型。
- `DeathRecovery/` — P2.5 `death-recovery` 矩阵：boss × 死亡时刻 × 目标数的死亡场 + 同窗无死亡基线，门与 `report.md` / `report.json`。
- `Episode/` — episode 分区、套件、轨迹、配对统计；`EpisodePolicyOptions` 是 `EpisodeOptions` → `BardPolicyOptions` 的唯一映射；`LeadTimeAnalyzer` / `LeadTimeReport` 是 B4 的纯函数分析器与报告值；`TrainingPerturbation`（C5）是训练侧扰动的纯值：`(seed, 场景)` → 五项固定偏移，**评估路径不构造它**；`PartyBuffPhaseSet` + `PartyBuffQuantile` + `PartyBuffPhase` / `PartyBuffResolution`（C3）是训练侧队友 buff 相位的唯一装载与分位解析：读 `brd-party-buffs-v1`，每 parse 取最早一次 `firstStarts`，nearest-rank 出固定分位，**评估路径拿不到它**。
- `Export/` — `PolicyBundle`、`CsvTable`（RFC 4180）与候选 schema 哈希。
- `Fflogs/` — v2（OAuth + GraphQL）网络通道；`fflogs-v2-schedule` 草稿。
- `Kpi/` — 五原则 KPI：只读采样环与计算器（`BardKpiCalculator`、`BardKpiJson`、`BardKpiTable`）；`eval kpi` 消费，不改决策/读数。
- `Kpi/Reference/` — 参考侧 KPI：v2 事件 + 重放铺同一个 `BardKpiInput`；事件流只由 `BardReferenceKpiFactReader` 读，`eval kpi-reference` 消费。
- `Kpi/Thresholds/` — A6 相对门槛：`BardThresholdsCalculator`（汇总 → `brd-thresholds-v1`）+ `BardThresholdsJudge`（判定粒度 / 不可比动作表）+ `BardBootstrap` / `BardDeterministicRandom`（逐份值重采样的确定性 CI）；`eval kpi-thresholds` 消费。
- `Kpi/Gate/` — A7 KPI 门（只读判定）：`BardKpiGate`（纯函数：报告 × 门槛 → 逐行 pass/regression/skip/missing）+ `BardKpiGateReport` / `BardKpiGateRow` / `BardKpiGateScenario` / `BardKpiGateThresholds`；`eval kpi --thresholds` 消费，不读世界、不读文件。
- `OgcdLoss/` — P4 `ogcd-loss`：跑默认臂、统计 `SecondOgcd` 的计划/兑现/替换/丢失与逐动作分桶，写 `report.md`/`report.json`。**`BardOgcdCommitDiagnostics` 也在这里**——包内只留 `IBardOgcdCommitObserver` 接缝与一个恒 `null` 的挂点；记账口径未改。
- `Facts/` — B6 事件级保真度：`FidelityCommand`（`fidelity` 子命令）+ `FidelityFightRunner` / `FidelityMeasurement` / `FidelityLogData` / `FidelityLogEvents` / `FidelityThresholds` / `DirectWorldReplay` / `FidelityRotationHost` / `ProcScriptDeriver`；只读参考侧日志、直接驱动世界，写 `artifacts/reports/fidelity/`。阈值是实测棘轮，口径见 `docs/contracts/brd-fidelity-v1.md`。
- `Decisions/` — D1 决策点数据集 + D2 分层一致率/后悔：`DecisionReplayHost`（B6 重放 + 影子策略观察 + D2 的切换点续跑）、`DecisionDatasetRunner`（逐 parse 重放与对账）、`DecisionJson`（`brd-decisions-v1` 的 JSONL / summary）、`DecisionStrata`（窗内/窗外、单/双目标、停手前后、死亡/复活之后）、`DecisionRegret`（Q(human) vs Q(ours) 与分桶）；`eval decisions` 消费，只读，口径见 `docs/contracts/brd-decisions-v1.md`。
- `Prices/` — D3 影子价格：`PriceEpisodePlan`（配对扰动 / 状态观测接缝；只走 `SetGauge` / `SetStatuses` / `DeclareParty` / `PutOnRecast` 四个现有世界接缝）、`PriceSampler` + `PriceFit`（决策帧采样、±1 单位续跑、配对 `ΔV`/`Δx` 与 NNLS 拟合）、`Nnls`（Lawson–Hanson 主动集，5 列、无外部求解器）、`PriceDocument`（`brd-prices-v1` 规范 JSON / `pricesHash` / 装载校验 / `Prices.g.cs` 确定性写出）；`eval prices` 消费，价格层只经 `--prices` opt-in。
- `Structure/` — D6 结构参数：`StructureConfig` / `StructureGrid` / `StructureGridSet`（四个整数与写死网格）、`StructureGate`（门算术的纯函数：0.3 % 噪声线 / 配对下界 / 两侧劣化 ≤ 0.5 % / 单配置墙钟 ≤ 20 s）、`StructureSearch`（训练族 11 场 × 配对种子的两轮坐标搜索 + Selection / HeldOut 补查）、`StructureReport`（`brd-structure-v1` 的规范 JSON / Markdown，口径见 `docs/contracts/brd-structure-v1.md`）；`eval structure` 消费，只报告门、不决定退出码。
- `Utility/` — D4 续期价值：`UtilitySampler`（沿生产决策帧采样、MC 续跑给 V_0、包前向模型给转移）、`UtilityFit`（分区岭回归 + 拟合值迭代 `V_{k+1} = max_a [r + V_k(s')]`、留出残差）、`UtilityAdvantageFit`（第二轮的逐动作 `Q(s,a)`：44 状态 + 21 动作特征、以逐动作 MC 的 Q 行为目标、状态内对照识别动作系数、整体与 contrast 两套 r²/rmse）、`UtilityGateArithmetic`（判据①②③的算术：D0 的 80 % / 配对下界 / dotUptime）、`UtilityRound`（编排 + `fit.json`/`fit.md` + 诱导策略端到端）、`UtilityDocument`（`brd-utility-v1` 规范 JSON / `utilityHash` / 装载校验 / `Utility.g.cs` 确定性写出）；`eval utility` 消费，价值层只经 `--utility` opt-in，口径见 `docs/contracts/brd-utility-v1.md`。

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
10. **评估路径永不扰动**：`--perturb=<seed>` 只 `train` 收；`eval` / `eval kpi` / `run` / `trace` / `baseline` 传它一律退出码 2（不是静默忽略）。`EpisodeOptions.PerturbSeed` 默认 `null`，为 null 时 `BardEpisodeRunner.Run` 一行扰动代码都不走；`eval --suite=selection` 的 aggregate 29 058.59 是这条的回归读数。D3 的 `--prices` 与 D4 的 `--utility` 是两条独立的 opt-in 开关：`EpisodeOptions.Prices` / `Utility` 默认都 `null`，为 null 时叶子和 `WorldFramePump` 的 after-advance 钩子都不存在，读数逐位不变；两层互斥（CLI 同给 → 退出码 2）。**C3 的 `--party-buffs` 同一条纪律**：只 `train` 收，`eval` / `eval kpi`（含 `decisions` / `ceiling` / `prices` / `utility` / `structure`）/ `run` / `trace` / `baseline` 一律退出码 2；`EpisodeOptions.PartyBuffs` 默认 `null`，为 null 时 `BardEpisodeRunner.Run` 一行相位代码都不走，世界保留 `SimulatedPartySpec.Default` 的 5 000 ms 支援窗。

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
- `--suite=train|heldout|selection|reference|death`；`run` 另有 `--seeds=`、`--split=`、`--bootstrap`。`reference` 是 C4 的三副本参考集（`lindwurm`/`m1s`/`m2s`，场景名与 `fights[].fight` 同名，`killScale=1.00`、无控制/禁用/运气脚本、单目标），**只服务 A7 的 KPI 门**，不进 `Selection()`、不参与选优。
- `--weights=path`：10 维 `BardTuning` 基因组（`ToWeights()` 顺序）；`GenomeLoader.LoadWeights` 只认这个长度，其它（含已删除的旧 388 维布局）一律抛。
- `--schedule=free|demo|immune|mix1..mix8|<boss轴id>`；`--rotation=handwritten` 是对照臂。
- `--window-plan=off|auto`（默认 auto）；`--song-plan=off|auto`（默认 auto）。
- `--kpi`：打开只读 KPI 采样（`EpisodeOptions.CollectKpi`，默认关；`EpisodeResult.KpiSamples`）。每帧一条 `BardKpiFrame` + 28 条动作行，同刻去重、容量 8192 帧；只采样、不参与决策，关掉时读数逐位不变。
- `--perturb=<seed>`（只 `train`，C5）：训练期世界扰动开关，默认关。`TrainingPerturbation.For(seed, 场景)` 用固定 SplitMix64 流（`BardDeterministicRandom`，种子 = seed × 场景名 ordinal FNV-1a，不用 `System.Random`）派生五项偏移：DoT 跳动相位 ±1.5 s、GCD 复唱 ±100 ms、队友支援窗起点 ±2 s、目标寿命 ±min(2 s, 5 % × 声明的 `despawnMs` 窗口)；提交延迟 ±100 ms 只生成、**不应用**（`BardPolicyOptions` 没有 decision lead 旋钮，100 ms 泵步长是生产时序）。同一代里所有候选共享同一组偏移；换 seed 或换场景就换偏移。评估侧永远走未扰动路径。
- `--party-buffs=<fight>.json`（只 `train`，C3）：训练侧队友 buff 相位，默认关（`EpisodeOptions.PartyBuffs` 为 `null` 时一行相位代码都不走）。装载一份 `brd-party-buffs-v1`（`artifacts/reports/party-buffs/<fight>.json`），只采信 `teammateBuffs[]` 里 `firstStarts.n >= minSamples` 的 status；每份 parse 取**最早一次** `firstApplyMs`，nearest-rank 出固定分位后写进世界的 `SimulatedPartySpec.SupportStartMs`（起点钳在 `[0, CycleMs − SupportDurationMs]`）。场景名 = 副本 id（`lindwurm` / `m1s` / `m2s`）或击杀截短变体 `<fight>-<整数>`（`lindwurm-93` / `lindwurm-88`）；其余场景退回默认 5 000 ms 并在训练日志逐场列出（`PartyBuffPhaseSet.Describe`）。`--party-buffs-quantile=p25|p50|p75`（默认 p50）只改取哪一档，不给 `--party-buffs` 时单给分位是参数错误（退出码 2）。**策略观测常量这一轮不动**（`BardObservation.PartyBuffStartMs` 仍是 5 000 ms），评估侧也仍走写死的相位：`eval` / `eval kpi` / `eval decisions` / `eval ceiling` / `eval prices` / `eval utility` / `eval structure` / `run` / `trace` / `baseline` 传 `--party-buffs` 一律退出码 2。同 seed 两跑逐位相同，换分位读数不同（`PartyBuffPhaseTests`）。
- **已删除的开关**：`--policy` / `--terminal-value` / `--ogcd-hold` / `--ogcd-commit` / `--plans` / `--gcd-arbitration` / `--dot-pricing` / `--legacy-pad` 一律抛 `NotSupportedException`（`--lookahead=greedy` 同样）；逐条见 [negative-results.md](../../docs/ai-acr/negative-results.md) §4/§11/§12。`--lookahead=beam` 仍接受（只为旧脚本不炸）。X2 另外删掉 `--windows` / `--arms` / `--beam` / `--candidates` / `--parses`（只服务已删除的实验命令），同样抛 `NotSupportedException`。
- `--beam-depth=N` / `--beam-width=N`（默认 8/8）与 `--ogcd-per-slot=N` / `--gcd-branches=N`（默认 2/6，D6）：束搜索的四个结构整数。它们经 `EpisodeOptions` → `BardPolicyOptions` → `BardSearchSettings` 进入 `BardSequenceSearch`，**不给时读数与引入前逐位相同**（`eval --suite=selection` 仍是 29 058.59）。`--ruler=off|from:to`。
- `--fail-below=<score>`（只 `eval` 收）：报完分数之后判门，分数**严格小于**它 → 退出码 1（相等通过）；不给就仍恒 0。`eval` 判 average objective、`eval --suite=...` 判 aggregate objective；其它子命令传它会抛 `ArgumentException`（退出码 2）。
- `--lead-time` / `--lead-time-json=<path>`（只 `eval` 收）：B4 提交提前量表；默认落 `artifacts/reports/lead-time/<scope>.json`，不给时输出逐字节不变。分析器在 `Episode/LeadTimeAnalyzer.cs`（纯函数），`--ai-run` 本轮未接（真实管线无逐帧候选面）。
- `eval kpi [--json=path] [--tag=name] [--thresholds=<path>] [--fail-on-regression]`：强制 `CollectKpi`，跑选中场景，打印五原则表与未测清单；`--json` 落 `brd-kpi-v1` JSON。拒绝 `--rotation=handwritten` 与 `--fail-below`。`--thresholds` 只读比较（读 `brd-thresholds-v1`；不给路径时发现 `config/thresholds-*.json`，恰好一份才用），逐行打 `PASS` / `REGRESSION` / `SKIP` / `MISSING`，恒退出 0；`--fail-on-regression` 时任一回归退出 1。只有 scenario 名与 `fights[].fight` 同名才比，合成场景打 `no-reference`；**要判三个副本就配 `--suite=reference`**（`lindwurm`/`m1s`/`m2s`，各吃到自己的门槛行），`--suite=selection` 只有 `lindwurm` 一场，其余仍是 `no-reference`；硬项 `control-violations > 0` / `dot-uptime < 0.95`（`DotBlocked` 场次除外）在任何场景都判、逐副本各一行。只读阶段 CI 不带这个 flag（B6 之后才转判红）。
- `eval kpi-reference [--sets=a,b,c] [--out=…] [--json=path] [--limit=N] [--require-full]`：参考侧同一套 KPI（v2 事件 + 重放，不建世界；缓存要过序列身份校验 ≥99%）。逐份 `<out>/<set>/kpi-<code>-f<fight>.json` + 汇总 JSON；缺数据逐条报原因（不补 0），有缺失且 `--require-full` → 退出码 1、某集 measured=0 → 2。口径见 `brd-kpi-v1.md` 的「参考侧输入（A5）」。
- `eval kpi-thresholds --summary=<path> --version=7.5 --generated-on=YYYY-MM-DD [--sets=a,b,c] [--fight-map=set=fight,…] [--out=…] [--config-out=…] [--against=<old summary|old thresholds>]`：把参考侧汇总（version 2，带逐份 `values`）折成相对门槛 `brd-thresholds-v1`（`R`、`n`、95 % bootstrap CI、`judge` / `status`）。`n ≥ 10` 才出线，掩码 / 不适用 / 只报各写状态、不补 0；`--generated-on` 必填且不读墙钟，同输入两跑逐字节相同；同一段文本写 `--out` 与 `--config-out`（后者进 git，A7 的 CI 只读）。`--against` 只打控制台。字段与刷新流程见 `docs/contracts/brd-thresholds-v1.md`。
- `eval ceiling --generated-on=YYYY-MM-DD [--fights=free,lindwurm] [--decisions=N] [--subsample=0.25] [--workers=N] [--out=artifacts/reports/ceiling] [--weights=path]`：D0 一步改进（`brd-ceiling-v1`）。**真 D0 = 顺序贪心策略**：沿当前轨迹的每个决策点，用生产策略续跑评估每个候选（`Q(s,a)` = 收场 `ExpectedDamage + PartyBuffDamage`），应用 argmax，推进到下一帧再评估；增益 = 整条贪心 episode 对基线。`D0b` 同一算法、每 `stride` 帧用 16 槽续跑评估，`D0b − D0` 比两条整条 episode。报告另留 `D0SumOfAdvantages`（每帧独立对同一基线比再求和）——那些差不可相加，只作上界、不进 gate。候选 = 策略自己的 ready GCD 候选面（`GcdCandidateSnapshot`，上限 20，顺序确定）；oGCD 留在生产策略的续跑里（包不暴露逐帧 oGCD 选项表，且本轮不改包）。combined 用 `EpisodeSuite.Aggregate` 的 120 秒折算公式与 Selection 权重（free 2.0 / lindwurm 1.5）。gate 只报告、不决定退出码：sequential combined D0 ≥ +0.3 % 且顺序 episode 的 dotUptime ≥ 95 % 且 ControlViolations = 0。`--out` 是目录（写 `ceiling.json` + `ceiling.md`）。
- `eval prices --generated-on=YYYY-MM-DD [--fights=free,lindwurm] [--price-stride=4] [--price-max-states=48] [--holdout-every=5] [--workers=N] [--out=artifacts/prices] [--weights=path]`：D3 影子价格拟合（`brd-prices-v1`，口径见 `docs/contracts/brd-prices-v1.md`）。沿生产轨迹的决策帧采样，每个状态只把**一个**特征扰动 ±1 单位（灵魂之声 ±1 点 / 诗心 ±1 层 / DoT 剩余 ±3 000 ms / 队友支援窗 ±3 000 ms / GCD 机会成本 = 生产续跑 vs 这一拍不交 GCD），两侧各跑一场**完整**续跑（复用 `CeilingHarness` 的 `BardPolicy` + `PolicyRotationHost` + `BardEpisodeRunner`，不另写世界驱动），`y = Q(+) − Q(−)`、`A = 观测到的 Δx`；NNLS（`β ≥ 0`）求解。产物 `prices.json` + `fit.json`/`fit.md`（逐系数估计/SE/95 % CI/训练-留出 rmse）+ `Prices.g.cs`；任何系数未拟合 → `prices.json` 保留 null、不写 `Prices.g.cs`、退出码 1。`--price-stride` / `--price-max-states` 只缩样、不改算术；`--generated-on` 必填，`prices.json` 同输入两跑逐字节相同。
- `--prices=<path>`（只 `eval` / `run` / `trace` / `baseline` 收）：装载一份 `brd-prices-v1`（schema/version/factsHash/pricesHash/非负全部校验），把五个系数接进搜索叶子（`Exact + Σ price·x − gcdOpportunity × 已用 GCD 槽`）。**默认关**：不给时 `BardPolicyOptions.Prices` 为 null，叶子与没有价格层逐位相同（`eval --suite=selection` 的回归读数不变）。价格层只做排序项，不进 KPI/目标。
- `eval utility --generated-on=YYYY-MM-DD [--fights=free,lindwurm] [--utility-max-states=N] [--utility-stride=N] [--utility-mc-states=N] [--utility-iterations=N] [--utility-lambda=L] [--utility-holdout-every=N] [--utility-ruler=off|from:to] [--utility-model=state|advantage] [--workers=N] [--out=artifacts/utility] [--weights=path]`：D4 续期价值拟合（`brd-utility-v1`，口径见 [brd-utility-v1.md](../../docs/contracts/brd-utility-v1.md)）。训练族 11 场的决策帧采样，候选面是 `CopyGcdCandidates`（**三道候选资格门关掉**），包前向模型给一格转移。`--utility-model=state`（默认，第一轮）：V_0 = 采样状态上的 `max_a Q^π(s,a)`（ceiling 续跑；没抽到的退回 8 槽分），然后拟合值迭代最多 N 轮（留出残差首降即停）。`--utility-model=advantage`（第二轮）：逐动作 MC 的 Q 行当目标，44 状态 + 21 动作特征（类别 + 交互），一次分区岭回归；叶子取 `Damage + max_a Q(s_leaf, a)`。产物 `utility.json` + `Utility.g.cs` + `fit.json`/`fit.md`；默认是**缩减轮**（max-states 240 / stride 4 / mc-states 240 / ruler 0:8），满轮设 max-states 0 / stride 1 / mc-states ~400 / ruler 0:40。判据①D0 的 80 %（+0.4968 %）、②配对 seed 95 % 下界 > 0、③dotUptime ≥ 95 %；只报告、不决定退出码。**2026-10-26 第一轮缩减轮未过①；第二轮（advantage）保持 opt-in，默认路径未改。**
- `--utility=<path>`（只 `eval` / `run` / `trace` / `baseline` 收）：装载一份 `brd-utility-v1`（schema/version/`model` 缺省 state/featureCount/features 顺序/factsHash/utilityHash/系数有限全部校验），把价值层接进搜索叶子：`state` 模型 `Damage + V(s)`、`advantage` 模型 `Damage + max_a Q(s, a)`（都**替换** `TerminalStock`）。**默认关**：不给时 `BardPolicyOptions.Utility` 为 null，叶子与没有价值层逐位相同。与 `--prices` 互斥（同给退出码 2）。`eval utility` 生产文件、自己不收它；`eval ceiling` / `eval prices` 明确拒绝。
- `eval structure --generated-on=YYYY-MM-DD [--seeds=0:1] [--workers=N] [--out=artifacts/reports/structure] [--weights=path] [--beam-depth=N] [--beam-width=N] [--ogcd-per-slot=N] [--gcd-branches=N]`：D6 结构参数的**坐标搜索 × 2 轮**（`brd-structure-v1`，口径见 [brd-structure-v1.md](../../docs/contracts/brd-structure-v1.md)）。网格写死 depth `4/6/8/10/12`、width `4/8/12/16`、ogcdPerSlot `1/2/3`、gcdBranches `4/6/8`；每个候选在训练族 11 场 × `--seeds` 个配对代上与现任**同场**求值，配对差值给 95 % bootstrap 下界。坐标胜者要同时满足训练相对增益 > 0.3 %、配对下界 > 0、单配置墙钟 ≤ 20 s，并且 Selection / HeldOut（mix5..8）两轴劣化都 ≤ 0.5 %。起始值 = 命令行四个整数（默认 8/8/2/6）。两轮四坐标全部落在噪声线内 ⇒ 报告 `stopReason=frozen-noise` 并写「不再搜」，否则冻结现值或给出新配置。产物 `structure.json` + `structure.md`；门只报告、不决定退出码（与 ceiling / utility 同）。`--generated-on` 必填且不读墙钟；`wallClockMs` 是唯一不逐位可复现的字段。默认 `--seeds=0:1`（11 场一代；20 秒/配置预算只容得下一代——`0:3` 会把样本翻三倍，depth=12 实测约 34 秒，撞墙钟门），未给 `--workers` 时按满核（≤ 20）并行配对样本。
- `eval ceiling` 不消费 `--prices` / `--utility`（D0 测的是无价格、无价值叶子），传它退出码 2。


## 评估口径

- `eval` 报均值与 [最差..最好]；`Selection` 的 aggregate 是 120 秒折算后的加权分。
- 旧的 `intent-match` / `dot-timing` / `window-order` 命令已在 X2 删除（传命令名抛 `NotSupportedException`）；窗内一致率与顺序的读数由 `eval decisions` / `eval ceiling` / `fidelity` 接管。
- `fit-terminal-value` 已删除（S3b：V 实测 −3.01 %，`--lambda` 一并删除，传入抛 `NotSupportedException`）。
- 训练与评估的基因组是 10 维 `BardTuning`（`Prior` 等于改造前的硬编码常量）；388 维解码已删除（X1）。
- 训练日志跟 `--out` 走；`--allow-research` 才放行研究 profile。

## 验证

```powershell
dotnet build tools/AEAssist4.BardAI.Trainer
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
