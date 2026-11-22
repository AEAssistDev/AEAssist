# AEAssist4.BardAI.Trainer — 离线训练与评估

离线无头训练与评估：把 `SimulatedCombatWorld` 与 Core 的生产调度器（`CombatScheduler` + `CombatFramePublisher`）对接。世界推进、执行宿主与仓库根来自 `tools/AEAssist4.CombatRoutine.Training` 的 `Host/`（全局 using）；本工程只保留诗人包适配、场景、KPI 与 CLI。产物落 `Output/Tools/BardAI.Trainer/`，引用 Core + Simulation + BardAI，禁止引用 Simulator。

## 目录结构

- `Commands/` — CLI 解析与 `episode` / `benchmark` / KPI 子命令，`ProcScriptLoader`。
- `Benchmark/` — FFLogs 重放、`ProcScript*`、`SequenceRotationHost`；只重放不进 fitness。
- `Dataset/` — 参考循环行形状与死亡/停手类型。
- `DeathRecovery/` — 死亡恢复矩阵（boss × 死亡时点 × 目标数）：`DeathRecoveryDotDowntime`、`DeathRecoveryTwin(Cache)`、`DeathScenarioCell`/`Grid`、`DeathTwinLoss`。
- `Observability/` — 逐帧装配 `EpisodeResult.Observability`（`EpisodeObservability`、`ObservabilityReadings`）；只读，不改决策。
- `Genome/` — 结构基因 `StrategyGene*`/`StrategyGenome*` 的搜索空间；不是权重、不是模型文件，生产不读。
- `Episode/` — 分区、套件、轨迹、配对统计；`EpisodePolicyOptions.ToPolicyOptions`、`TrainingPerturbation`。
- `Facts/` — 事件级保真度（`fidelity` 子命令与 runner）。
- `Analysis/` — 只读研究面：`analyze deviation|apex|apex-shadow|headroom|death-loss`；`priority-facts`（`ActionEffectModel` 建动作 → 状态 → 档位依赖图与缺口，`PriorityFactsTable` 是其静态投影）；`priority-model`（`PriorityModel` 逐事件复算期望伤害，主判据 `PriorityRolloutPolicy` 每 GCD 用当帧 `PlannerState` 重解、`PriorityBeam` 前推）；`search table`（`PriorityBucket`/`PriorityTable`/`PriorityTablePolicy` 的「桶 × 车道 → 动作 id」稳定 JSON）。判据是期望伤害增益，不达标即判负并给逐来源对比。
- `Fflogs/` — v2 网络通道与草稿；`ReferenceCadence` 是参考 GCD 中位数的唯一来源。
- `Kpi/` — 五原则 KPI 采样环与计算器；`Reference/`、`Thresholds/`、`Gate/`。
- `Scenario/` — `eval scenario`（`scenario-v1`）、`ScenarioRunner`、`RoutineHost`（`IPolicyProvider` 注入点）；配对判决（`--paired`，`paired-v1`）：`PolicyAssembly`、`PolicySnapshot`、`PairedHoldPolicy`、`PairedDelta`、`PairedScenarioCommand`。
- `Search/` — `search run`：`SearchKnob(s)`、`SearchSpace`（`bard-search-space-v1`）、`SearchPoint`、`PairedEvaluator`/`AxisEvaluator`、`ChampionLoop`（坐标下降 + 拟合/确认集）、`RegretProposal`、`SearchCommand`；自对弈 `LeagueStore`、`PfspSampler`、`SelfPlayMatch`/`PrincipleGate`（G1–G4）、`HardSet*`、`MatchLedger`/`SelfPlayReport`。**搜索的接受只是提案，进生产还要过第三轴 + KPI + 机制一句话。** 另有 `search genome`（`Genome*`）与 `--optimizer=cmaes`（`CmaEs*`）。
- `Solver/` — `solve response`：`WindowPlacer`（整窗在可打段内）、`ResponseSolveCommand`（写 `bard-response-v1`）、`AxisFileWriter`。
- 根目录 — `Program`（CLI 分发）、`TrainingWorld`、`BardEpisodeRunner`、`EpisodeScenario(s)`、`HandwrittenBardRotation`、`PolicyRotationHost`、`AoeHandling*`、`SingleTargetScope`。

## 新职业复用边界

可直接引用：`CombatRoutine.Training` 的 `Host/`（`WorldExecutionHost`、`WorldFramePump`、`RepositoryRoot`、`EpisodeSplit`/`EpisodeTraceWriter`/`PairedStats`）与保真/事件设施（`FidelityProfile`、施法 ledger、认证、`CsvTable`）；`Contracts` 的 `Timeline/`（`TimelineScheduleReader`、`CombatTimeline`）。仍留本工程、新职业需重接的层：包适配（`BardEpisodeRunner`、`PolicyRotationHost`、`HandwrittenBardRotation`）、场景（`EpisodeScenario(s)`、`TrainingWorld`、`DeathScheduleFactory`）、指标（`Kpi/**`、`Kpi/Gate`）、数据（`Fflogs/**`、`Dataset/**`）、命令（`Commands/**`、`Scenario/**`，CLI 骨架与报告骨架可抄）。

## 核心规则与不变量

1. **Profile 门禁**：`TrainingWorld` 初始化必须通过 `Profile.RequireDeployable`；研究口径必须给 `--allow-research`；`tableHash` 不匹配拒绝启动。
2. **严格确定性**：同 seed 两次运行逐位一致；不用 `System.Random`；按停点推进（事件批 / 提前入队的出手 / 倒计时归零），每个停点求值一次。
3. **场景分区**：`Training`（11 场轮换）、`Selection`（5 场固定，唯一跨代尺子）、`HeldOut`（mix5..8，不参与选优）、`Reference`（`lindwurm`/`m1s`/`m2s`，只服务只读 KPI 门）、`Phase`（8 场相位压力，只测不选）、`Death`（死亡网格）；长度与局面族由 `EpisodeScenarios.ForSeed` 按 seed 哈希选。起手状态族 `--opener=none|2g100|3g100|4g100`：`none` 是生产与 `eval`/`trace` 的默认，其余三档是**更差的离线对照臂**（`selection` 上比 `none` 低 287.89）。
4. **目标函数**：`ObjectiveValue = WeightedPotency / max(1, ActiveMs) × 120_000`，`WeightedPotency = Σ 威力 × 增伤倍率`（只乘增伤，不含信念/暴击/直击/DoT 速度），无塑形项；`Aggregate` 只按场景权重平均。口径见 [`objective-v3.md`](../../docs/contracts/objective-v3.md)。
5. **场景权重**：判决看逐副本配对 Δ + 符号检验，**没有固定的 0.3% 接受/拒绝线**（0.3% 低于 20 副本中位半宽，只作效应量下限）。
6. **没有权重/没有模型文件**：有 `Genome/` 与 CMA-ES，但没有 `--weights` / `train` / `bundle`、没有梯度、不落模型文件；决策层没有位策略与教师蒸馏，策略出口是包外的 `IPolicyProvider`。
7. **隔离边界**：禁止引用 Simulator；训练器不修改包逻辑，只做重放与读数。
8. **评估永不扰动**：`--perturb` 不是命令行开关，只由 `EpisodeOptions.PerturbSeed` 在训练侧打开；命令行传入返回退出码 2。
9. **队友 Buff**：统一为 `SimulatedPartySpec.Default`（每 120s 窗口 [5s, 25s) 增伤 ×1.15）。
10. **保真度规则**：直伤 `SourceId` 记动作 ID、DoT 记状态 ID（`1200`/`1201`）；汇总保留未配对列表；自比自控制臂传 `bossActorId: 0`；多目标按 actor 路由；匹配锚定施法时刻（`DamageAnchorMs = 2000`）；buff 止边看时长与绝对时刻。
11. **不支持的开关**：`--plans`、`--dot-pricing`、`--policy`、`--verify`、`--regret`（`eval` 一侧）传入即退出码 2；例外只有 `search run --verify=<set>`（只报告不回流）与 `search run --regret=<path>`（只排尝试顺序），见 `docs/ai-acr/search.md`。

## 常用命令与关键参数

```powershell
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Release -- eval kpi --allow-research --json=artifacts/reports/kpi/a1.json
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Release -- death-recovery --allow-research --out=artifacts/reports/death-recovery
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research
```

- `death-recovery`：3 boss × 8 死亡时点 × 1/2 目标。五档门禁：`death-edge`（死亡/复活各 1 次）、`recovery-incomplete`、`recovery-over-budget`（120s 内完成）、`burst-held`（爆发锁释放）、`reopened-burst`（`BurstJustOpened` 时 `reopenedBurst == 0`）；30s post/baseline 比值与 `recoveryGcds` 只作诊断。
- `--suite=train|heldout|selection|reference|phase|death`：按场景并行（`--threads`）；`phase` 只测不选。
- `--song-plan=off|auto`：只剩恢复期续歌；开窗时机由时间轴与策略数据决定。没有 `--window-plan`，`--beam-depth`/`--beam-width`/`--ogcd-per-slot`/`--gcd-branches`/`--candidate-prior`/`--force-window-ms` 传入即抛 `NotSupportedException`。
- `--fail-below=<score>`：低于阈值返回退出码 1；`--target-burst-gcd` 只给「双团辅落在第几个 GCD」这个**期望**，不请求固定序列；`--party-shift-ms` 平移队友爆发/支援窗（只改 `PartyBuffDamage`/`ExpectedDamage`）；`--opener-potion=on|off`。

## 观测层读数

`EpisodeResult.Observability` 只读、不进决策；场景行逐项打印（`songLapse`、`dotSnapshot`、`coda`、`buffOverlap`、`lockPerAction`、`ironJaws` 等），行形状见 `Observability/ObservabilityReadings.cs`，逐项语义见 `docs/ai-acr/evaluation.md`。门禁只钉 `songLapse` 的 `0ms/0`。

## 退出码

- 0：成功且通过门禁。1：完成但门禁未达标。2：用法错误、参数非法或数据缺失。
