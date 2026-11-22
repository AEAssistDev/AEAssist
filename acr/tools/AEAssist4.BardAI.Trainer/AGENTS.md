# AEAssist4.BardAI.Trainer — 离线训练与评估

离线无头训练与评估：把 `SimulatedCombatWorld` 与 Core 的生产调度器（`CombatScheduler` + `CombatFramePublisher`）对接。世界推进、执行宿主与仓库根来自 `tools/AEAssist4.CombatRoutine.Training` 的 `Host/`；本工程只保留诗人包适配、场景、KPI 与 CLI。输出目录 `Output/Tools/BardAI.Trainer/`，引用 Core + Simulation + BardAI，禁止引用 Simulator。

## 目录结构

- 世界推进、执行宿主与仓库根由 `AEAssist4.CombatRoutine.Training` 的 `Host/` 提供；本工程通过全局 using 使用。
- `Commands/` — CLI 选项解析、episode / benchmark / KPI 子命令，以及 `ProcScriptLoader`（`--proc-script` 运气脚本装载）。
- `Benchmark/` — FFLogs 重放、`ProcScript*` 与 `SequenceRotationHost`，只做重放不进 fitness。
- `Dataset/` — 参考循环行形状与死亡/停手类型。
- `DeathRecovery/` — 死亡恢复矩阵：boss × 死亡时点 × 目标数，评估恢复门禁与报告；`DeathRecoveryDotDowntime` 是矩阵读数 `dotDowntimeMs` 的自由函数（活着且目标可选中、但两条 DoT 缺一条的累计毫秒），`DeathRecoveryTwin`/`DeathRecoveryTwinCache` 是同一轴的无死亡孪生与其按轴缓存；`DeathScenarioCell`/`DeathScenarioGrid`/`DeathTwinLoss` 是 `analyze death-loss` 的一格、网格与逐格损失口径。
- `Observability/` — 逐帧装配 `EpisodeResult.Observability`：`EpisodeObservability`（只读采样：歌断档、DoT 存活与停摆、buff 交叠、动画锁）与 `ObservabilityReadings`（只读汇总形状）；不新增世界状态、不改决策。
- `Genome/` — 结构基因（`StrategyGene*`、`StrategyGenome*`）：属性面的人造搜索空间与枚举，供 `search genome` 与 CMA-ES 用；**不是权重、不是模型文件**，生产路径不读它。
- `Episode/` — episode 分区、套件、轨迹、配对统计；`EpisodePolicyOptions.ToPolicyOptions` 把 `EpisodeOptions` 映射成 `BardPolicyOptions`；`TrainingPerturbation` 只服务训练世界，评估路径不构造。
- `Facts/` — 事件级保真度（`fidelity` 子命令与 runner）。
- `Analysis/` — 只读研究命令：`analyze deviation`/`apex`/`apex-shadow`/`headroom`，以及 `analyze priority-facts` 的动作效果账（`ActionEffectModel` 从 `GeneratedFacts` + `BardActions` + `BardActionTable` 的声明建「动作 → 授予状态 → 使能动作 → 条件档」依赖图与 facts 缺口清单；`PriorityFactsTable` 只是它在无 buff、无状态时的静态投影，复唱折算率不冒充可达速率、`refreshOnly` 的 DoT 单列；`PriorityFactsCommand` 只打印并写 markdown，不进策略数据）。`analyze priority-model` 是三段式：`PriorityModel` 吃「已执行的决策时间线 + 战斗长度 + 队伍剖面」逐事件复算期望伤害（`PriorityModelProfile` 定口径：DoT 3 秒网格相位、命中率/信念/DoT 速度、队伍支援窗；DoT 宿主按观测时间轴逐跳取，proc 按 `ProcScriptDeriver` 的同一份序号序列判；它不吃 `world.TotalExpectedDamage`，只拿来对账），`PriorityBeam` 以世界时钟的 GCD 为 epoch 在模型上前推（宽 32 可调 `--beam=`，评分 = 累计期望伤害 + 那一刻还挂着的 DoT 存量）。主判据的解是 **`PriorityRolloutPolicy`（receding horizon）**：每个 GCD 拿当帧真实 `PlannerState` 重解——把量谱/状态剩余/已用次数搬进模型（`PriorityModel.Restore` + `PriorityModelSeed`），对当帧每个候选各走一遍前向 rollout（`--horizon=`，默认 8 拍；1 步前瞻不达标时续打升成宽 `--rollout-beam=` 的 beam），oGCD 车道退回宿主贪心。`PriorityStateTable`（桶 = 战歌 × 灵魂之声档 × 诗心档 × proc × 两条 DoT 各自的剩余档 → 每车道动作优先级）与 `PriorityStatePolicy` 保留为诊断/兜底口径，`PriorityPlanPolicy` 是时刻索引对照。判据是**期望伤害**增益 ≥ +1 %（实际伤害会因暴击/直击累加器错位而虚高，只当旁证），不达标就如实判负并给逐来源条数对比与模型后悔值。保真门、beam 规模、两遍 rollout（1 步前瞻 / beam 前瞻）、状态表规模、逐来源对比与已知边界都写进 `artifacts/analysis/priority-model.md`。`search table`（实现在 `Analysis/PriorityTableCommand.cs`，属本条目的研究面、不进生产策略）是 S3 的第三段：`PriorityBucket` 只从 `PlannerState` 可见字段算桶（战歌 × 灵魂之声档 × 诗心档 × proc × 两条 DoT 取更差档 × 自身增伤 × 爆发窗三档 × 目标数档 × weave 档 × 窗距离档，键空间 138240，表行数硬上限 2000——上限保护产物大小，不是维度够不够细；爆发窗是「未声明 / 窗外 / 窗内」电平，再加「距下一窗起点」四档（`inside` / `≤1 GCD` / `≤3 GCD` / `>3 GCD`，没声明或没有未来窗落 `unknown`；距离来自 `PlannerState.NextBurstInMs`）；世界侧队伍支援窗不进 `PlannerState`，free 轴上该位恒为「未声明」）。`PriorityTable` 是「桶 × 车道 → 有序动作 id」并用固定键序/缩进/`\n` 做逐字节稳定的 JSON（`kind` + `version`，默认落 `artifacts/analysis/priority-table.json`，只有显式指到 `acr/config/` 才写配置树；`--resume` 从同一路径读回起点，坐标上升可跨进程累积），`PriorityTablePolicy` 取列表头第一条在候选域里的动作、列表缺失或不在域时退回宿主贪心并按 `PriorityStateLaneStats` 记 `NoBucket`/`NoCandidate`/`Accepted`（这三个数由 `PriorityTableEvaluator` 抄进 `PriorityReplayStats` 进报告，「报告里读得到」这句话才成立）。`PriorityTableEvaluator` 用 `policyFactory` 注入这张表（并叠 `PairedHoldPolicy` 与 `PriorityRecordingPolicy`）跑完整配对重放，`PriorityTableSearch` 做坐标上升：每轮回放 dev 记录「桶 / 车道 / 候选 / 当前选择」，对热点桶把候选第 2/3 名提到第 1，`--hot-tiers=<n>` 让每轮给每个窗距离档保底 n 个热点（默认关；关掉时 `gt3gcd` 一档能独占 80 % 的窗口，窗前两档进不了候选）；**判据 v2：三条 dev 逐条 Δ期望伤害 ≥ 0 且合并均值 > +0.10 % 才接受**（v1 用中位，n=3 时等价于「至少两条各自涨 >0.10 %」，会把「三条都不亏、一条严格为正」的局部改进整批拒掉；防过拟合由逐条 ≥0 承担，防噪声由合并均值承担），每条提议同时记决策哈希差分（`DecisionHash` 是**提交指纹**：`Submit` 每选中一个动作就记一条「（时刻, 动作 id）」，零伤害动作也记、同一动作换时刻也变，所以 `decisions changed, expected damage flat` 是这一族的常态而不是矛盾；`same decisions` / `mean gain below +0.10 %` 是另外两类拒因），接受后当前读数换成候选读数。判据默认读 `ScenarioReplicaReading.PolicyExpectedDamage`——S2 的教训是模型**边际**不准时不能当裁判，模拟器自己的期望伤害才是确定性的裁判；`--judge=damage` 改读世界结算伤害 `PolicyDamageDealt`（含队伍支援窗/增伤/暴击/直击，只换裁决、不换生产 `ObjectiveValue`），`--judge=expected` 是缺省、与历史读数逐位可比；表达力由 `--promote-depth`（候选第 2..depth+1 名都能提到第 1，默认 2 = 旧行为）与 `--moves=promote+hold`（额外生成「扣住」提议：把某 oGCD 桶的整条车道清空，表示这格 weave 空着，表里记 `"hold": ["ogcd"]`；只对 oGCD 生成——GCD 空闲是少打一拍，不是攒资源；缺省 `promote` 与历史逐位相同）；学完再跑三轴 20 副本 + G1–G4（`SelfPlayJudge`/`PrincipleGate`），G2 在决策逐位相同时记 `skip`（`SelfPlayJudge` 的共享语义不动，解释只在报告一侧），四门全过且三轴无任一集显著为负才叫可提案，报告写 `artifacts/analysis/priority-table.md`（头部固定写运行标签与判据版本）。`--constraint-profile` 是**基线侧**（生产贪心）的档，`--candidate-profile` 才是表策略的档（缺省同前者）；给候选侧 `hard+order` 就关掉启发式裁剪，把被 `BardPruneRules` 裁掉的动作放回候选域——两侧不同档时报告必须写明，否则「换序」与「换候选域」的读数会混在一起。2026-11-21 的 A 方案（宽域、预算 300）得 93 条提议 1 接受，20 副本验证 reference-102 −0.54 %，判负；读数见 `docs/ai-acr/negative-results.md` 的「A 方案」段。 2026-11-21 的表达力第一步（`--promote-depth=4 --moves=promote+hold --judge=damage`，预算 300）得 95 条提议 2 接受、扣住 0 接受，20 副本 reference −0.45 % / reference-102 −0.19 %，判负；同批读数还钉住 `--judge=damage` 在 3 条 dev 副本上的噪声大于判据门槛（伤害判据至少要 10 条 dev 副本或配对符号检验）。
- `Fflogs/` — FFLogs v2 网络通道与草稿；`ReferenceCadence` 是参考 GCD 中位数的唯一来源。
- `Kpi/` — 五原则 KPI 采样环与计算器；子目录 `Reference/`（参考侧）、`Thresholds/`（相对门槛）、`Gate/`（只读门禁）。
- `Scenario/` — 单副本重放链路：`eval scenario` 报告（schema `scenario-v1`）、`ScenarioRunner` 重放与 ratio、`RoutineHost` 宿主（`IPolicyProvider` 注入点，构造时装 `GreedyPolicy`，策略失败直接不决策），以及这条链专用的常量、确定性随机流、bootstrap 汇总、动作计数与动作 id 映射。配对判决（`eval scenario --paired`，schema `paired-v1`）也在这里：`PolicyAssembly`（排班 + 五个标量 + 候选扣留的指纹）、`PolicySnapshot`（快照与 `scenario-v1` 报告都能当基线）、`PairedHoldPolicy`（评估侧装饰器，扣留候选不改生产）、`PairedDelta`（逐副本 Δ + 符号检验）、`PairedScenarioCommand`。
- `Search/` — 自主搜索（`search run`）：`SearchKnob`/`SearchKnobs`（闭集旋钮与形状范围）、`SearchSpace`（`bard-search-space-v1` 的加载与校验）、`SearchPoint`（读/写单个旋钮，读写必须还原同一装配）、`PairedEvaluator`（换装配的配对评估）、`AxisEvaluator`（换世界的配对评估）、`ChampionLoop`（坐标下降 + 拟合集/确认集两道闸）、`RegretProposal`（`--regret=`：把 `analyze deviation` 的逐点后悔值按动作归到旋钮，只排尝试顺序）、`SearchCommand`（命令行、封存集硬拒、`--verify` 事后核对、JSONL 账目）；自对弈一整套：`LeagueSnapshot`/`LeagueStore`（只增不改的成员册，按指纹去重）、`PfspSampler`（`(1−胜率)²` 权重、按 tag+轮次可复现）、`SelfPlayMatch`/`PrincipleGate`（G1 威力 / G2 严格窗伤害 / G3 原则账 / G4 困难样本）、`HardSet*`（`search hard-set` 的抓点、存储与逐点判决）、`MatchLedger`/`SelfPlayRound`/`SelfPlayReport`（`--self-play=on` 的一轮：抽对手、配对、全过才提升、写 `matches.jsonl` 与 `report.md`）。判据与护栏见 `docs/ai-acr/search.md`：**搜索的接受只是提案，进生产还要过第三轴 + KPI + 机制一句话**。结构基因与连续优化是同一条 `search` 面的另外两个入口：`GenomeSearchCommand`/`GenomeCommand`/`GenomeFitness`/`GenomeCoordinate`/`GenomeOptimizer`/`GenomeSearchOptions`（`search genome`，离散结构基因）与 `CmaEsOptimizer`/`CmaEsRun`/`CmaEsGeneration`（`search run --optimizer=cmaes`，连续取值）；`search genome` 没有 `--optimizer` 参数。
- `Solver/` — 应对轴求解（`solve response`）：`WindowPlacer`（爆发窗落位的候选生成，硬约束"整窗在可打段内"）、`ResponseSolveCommand`（候选评估、两道闸、写出 `bard-response-v1` 与 JSONL 账目）、`AxisFileWriter`（把候选窗写进轴文件的副本）。`--party=follow` 世界已落地（G3）。**口径注记**：G3.5 的判决（"支援窗只经 `DamageMultiplierFor` 乘进伤害、fitness 是原始威力，所以窗位不可观测"）是在 **v2 原始威力**尺子上做的；现行 v3 的 `WeightedPotency` 乘的正是 `DamageMultiplierFor` 的倍率，**队伍支援窗（`PartySupportMultiplier`）因此进了分子**，该前提不再成立。但求解器尚未在 v3 尺子上重跑，`written=no` 仍是 v2 的结论，不是 v3 的读数。判决见 `openspec/changes/archive/2026-11-22-fight-and-response-axis/tasks.md` 的 R3.0/R4。
- 根目录 — `Program`（CLI 分发）、`TrainingWorld`、`BardEpisodeRunner`、`EpisodeScenario(s)`、`HandwrittenBardRotation`、`PolicyRotationHost`、`AoeHandling*` 与 `SingleTargetScope`。

## 新职业复用边界

已抽到公共工程、写新职业训练器时直接引用：

- `CombatRoutine.Training` 的 `Host/` — `WorldExecutionHost`、`WorldFramePump`（事件驱动推进、每个停点求值一次）、`RepositoryRoot`、`EpisodeSplit`/`EpisodeTraceWriter`/`PairedStats`。
- `CombatRoutine.Training` — `FidelityProfile`（DoT/自动攻击/认证 buff 的可注入事实）、事件记录、保真测量/严格匹配/施法ledger/认证、`CsvTable`。
- `Contracts` 的 `Timeline/` — 时间轴解析与通用查询（`TimelineScheduleReader`、`CombatTimeline`）。

仍留在本工程、新职业需要自备或另抽的部分：

| 层 | 内容 | 新职业处理 |
|---|---|---|
| 包适配 | `BardEpisodeRunner`、`PolicyRotationHost`、`HandwrittenBardRotation` | 换成该职业的 rotation host 与状态投影 |
| 场景 | `EpisodeScenario(s)`、`TrainingWorld`、`DeathScheduleFactory` | 按职业重写场景与分区 |
| 指标 | `Kpi/**`、`Facts/FidelityThresholds`、`Kpi/Gate` | 复用采样/报告骨架，替换动作与状态口径 |
| 数据 | `Fflogs/**`、`Dataset/**`、`Commands/ReferenceKpiCommand` | FFLogs 通道可复用，事件到职业语义的映射要重写 |
| 命令 | `Commands/**`、`Scenario/**` | CLI 骨架可抄，重放链路按职业重接 |

再往下拆的收益已经很低：`EpisodeSuite`/`LeadTimeAnalyzer`/`TrainingPerturbation` 都直接依赖 `BardState`/`BardActions`，抽成接口只会把职业类型塞进公共层。新职业训练器应以本工程为模板复制命令与场景，而不是追求一个能配置出任意职业的通用训练器。

## 核心规则与不变量

1. **Profile 门禁**：`TrainingWorld` 初始化必须通过 `Profile.RequireDeployable`；研究口径必须给 `--allow-research`；`tableHash` 不匹配拒绝启动。
2. **严格确定性**：同 seed 两次运行逐位一致；世界内部不用 `System.Random`；按世界的停点推进（事件批 / 提前入队的出手 / 倒计时归零），每个停点求值一次。
3. **场景分区**：`Training`（11 场轮换）、`Selection`（5 场固定，唯一跨代尺子）、`HeldOut`（mix5..8，永不参与选优）、`Reference`（`lindwurm`/`m1s`/`m2s` 三条真实轴，只服务只读 KPI 门）、`Phase`（8 场相位压力族，只测不选）、`Death`（死亡网格）。**长度族**按 seed 抽：`EpisodeScenarios.ForSeed` 用同一哈希的三段位选轴（free + mix1..4）、控制局面（正常 / 关爆发 / 关 DoT / 轮换禁用）与时长（`--episode-ms` 的 ±10 %，201 档），不由随机数决定。**起手状态族**是 `--opener=none|2g100|3g100|4g100`：`none` 是生产与 `eval`/`trace` 的默认（生产根本不声明固定序列），其余三档是**更差的离线对照臂**（`selection` 上比 `none` 低 287.89），不得写成「生产同款」。
4. **目标函数**：`ObjectiveValue = WeightedPotency / max(1, ActiveMs) × 120_000`，`WeightedPotency = Σ 威力 × 增伤倍率`（只乘增伤，不含信念/暴击/直击/DoT 速度），无塑形项；`Aggregate` 只按场景权重平均，不二次折算。v2 的 `TotalPotency / max(1, ActiveMs) × 120_000`（每 120 秒原始总威力）读数**不可比**，见 [`objective-v3.md`](../../docs/contracts/objective-v3.md)；旧读数只作历史记录（加口径注记，不改原文）。
5. **场景权重**：`Selection()` 是固定的 5 场；判决看逐副本配对 Δ + 符号检验，**没有固定的 0.3% 接受/拒绝线**（0.3% 低于 20 副本中位半宽，只作效应量下限）。
6. **没有权重/没有模型文件**：有 `Genome/`（结构基因）与 `search genome`、CMA-ES（`search run --optimizer=cmaes`），但训练器仍**没有 `--weights` / `train` / `bundle`**、没有梯度、不落任何模型文件；生产侧没有可训参数集，决策层没有位策略与教师蒸馏，策略出口是包外的 `IPolicyProvider`。
7. **隔离边界**：禁止在此引用 Simulator；训练器不修改包逻辑，只做重放与读数。
8. **评估永不扰动**：`--perturb` 不是命令行开关，只由 `EpisodeOptions.PerturbSeed` 在训练侧打开；命令行传入返回退出码 2。
9. **队友 Buff**：全局统一为 `SimulatedPartySpec.Default`（每 120s 窗口 [5s, 25s) 增伤 ×1.15），无分副本改写。
10. **保真度规则**：
    - 直伤 `SourceId` 记录动作 ID；DoT 记录状态 ID（`1200`/`1201`）；汇总必须保留未配对列表。
    - 自比自控制臂传 `bossActorId: 0`；多目标按 actor 路由至主目标、`boss2` 与小怪槽（三格）。
    - 匹配锚定施法时刻（`DamageAnchorMs = 2000`）；buff 止边综合考量时长与绝对时刻。
11. **不支持的开关**：`--plans`、`--dot-pricing`、`--policy`、`--verify`、`--regret` 等（`eval` 一侧）传入即退出码 2；唯一的两处例外是 `search run --verify=<set>`（事后核对，只报告不回流）与 `search run --regret=<path>`（只排尝试顺序），见 `docs/ai-acr/search.md`。负结果与读数详见 `docs/ai-acr/negative-results.md`。

## 常用命令与关键参数

```powershell
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Release -- eval kpi --allow-research --tag=a1 --json=artifacts/reports/kpi/a1.json
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Release -- death-recovery --allow-research --out=artifacts/reports/death-recovery
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fidelity --fight=lindwurm
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research
```

- `death-recovery`：3 boss × 8 死亡时点 × 1/2 目标。五档真实门禁：① `death-edge`（死亡/复活各 1 次）；② `recovery-incomplete`；③ `recovery-over-budget`（120s 预算内完成）；④ `burst-held`（爆发锁释放）；⑤ `reopened-burst`（`BurstJustOpened` 时 `reopenedBurst == 0`）。30s post/baseline 比值与 `recoveryGcds` 仅为诊断信息，不构成门禁。
- `--suite=train|heldout|selection|reference|phase|death`：`eval --suite` 按场景并行（`--threads`）。`death` 从 `--suite=death` 单独跑，`phase` 只测不选。
- `--song-plan=off|auto`：只剩恢复期续歌的含义（`auto` = 复活后按歌循环的下一首续）。开窗时机由时间轴与策略数据决定；没有 `--window-plan`，`--beam-depth`/`--beam-width`/`--ogcd-per-slot`/`--gcd-branches`/`--candidate-prior`/`--force-window-ms` 传入即抛 `NotSupportedException`。
- `--fail-below=<score>`：`eval` 门禁，低于阈值返回退出码 1。
- `--lead-time`：打印决策提前量分析并输出报告。
- `--target-burst-gcd=<2..16>`：只给"双团辅落在第几个 GCD"这个**期望**，不请求固定序列——具体打哪个动作、每拍打什么仍由候选收益与策略数据算（与 `--opener=` 是两条独立的路，后者跑的是离线对照用的固定序列）。
- `--party-shift-ms=<毫秒>`：把队友的爆发窗与支援窗一起平移，用来问"这套起手适合哪支队伍"。它只改 `PartyBuffDamage`/`ExpectedDamage`，不改 `TotalPotency`（自己的原始威力与队伍相位无关）。
- `--opener-potion=on|off`：起手这一段喝不喝爆发药。`off` 压满第一个爆发窗（目标拍起 8 拍），第一瓶落到下一个窗头。
- `--opener=none|2g100|3g100|4g100`：**默认 `none`**——不声明固定序列，与生产一致（生产根本不声明 plan）。`2g100/3g100/4g100` 是离线对照臂（`selection` 上比 `none` 低 287.89），跑固定序列只为拿对照读数，不是生产口径。
- `--skill-speed=1000..1300`：技能速度档，折成 GCD 基准时长与 DoT/复唱节拍；不给就是 2500 ms 基准。
- `--gcd-jitter-ms=<毫秒>`：GCD 抖动上界（≥ 0），用来测「GCD 不整拍」时策略是否还成立。
- `--lock-profile=default|stress`：动画锁剖面；`stress` 把每次锁拉长，专测织入槽被锁吃掉时的退让。
- `--death-family`：`eval --suite=death` / `analyze death-loss` 用 `EpisodeScenarios.TrainingWithDeaths` 那一族死亡轴；`--seed` 收 `<from>-<to>` 区间（`ForSeed` 的长度族与局面族都由 seed 决定）。

## 观测层读数（`EpisodeResult.Observability`，只读、不进决策）

`EvalCommand` 的场景行逐项打印，判缺口时按名字读：

| 读数 | 含义 |
|---|---|
| `songLapse` | 歌断档（累计毫秒 / 次数）；门禁要求 `0ms/0` |
| `recastMargin` | 复唱余量（`none` = 没有可复用动作） |
| `dotSnapshot` | DoT 快照倍率直方图（桶口径 **≥ 1.15**；实测落点 `1.40`/`1.48`） |
| `ppStacks` | 诗心层数分布（完美音调兑现时机） |
| `coda` | 尾声种类与枚数（`rf1..3` / `enc1..3`，光明神的最终乐章层数与终章门看这里） |
| `buffOverlap` | 团辅与 GCD 的交叠秒数（raging / bv / rf / pot）；**不是**收益判据，P5.2 的收益来自少抢窗头而不是加长重叠 |
| `lockPerAction` | 逐动作动画锁（peak / span），`stress` 剖面的主读数 |
| `weaveDenied` | 本场被织入容量拒掉的次数 |
| `noteSkipped` | 策略跳过的机会（按来源分：`song:` 等） |
| `obsGapMs` | 观测断档毫秒（帧缺失） |
| `ironJaws` | 四条 IJ 的时刻与倍率（`<时刻>s@<倍率>`） |

## 退出码

- 0：执行成功且通过门禁。
- 1：执行完成但门禁未达标。
- 2：用法错误、参数非法或数据缺失。
