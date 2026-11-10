# AEAssist4.BardAI.Trainer — 离线训练与评估

离线无头训练与评估：将 `SimulatedCombatWorld` 与 Core 生产调度器（`CombatScheduler` + `CombatFramePublisher`）对接。世界推进与执行宿主来自 `tools/AEAssist4.CombatRoutine.Training` 的 `Host/`（同一工程还给通用保真测量）；本工程只保留诗人包适配、场景、KPI 与 CLI。输出目录 `Output/Tools/BardAI.Trainer/`，引用 Core + Simulation + BardAI，禁止引用 Simulator。

## 目录结构

- 世界推进、执行宿主与仓库根由 `AEAssist4.CombatRoutine.Training` 的 `Host/` 提供；本工程通过全局 using 使用。
- `Commands/` — CLI 子命令实现类与 `CliOptions`。
- `Benchmark/` — FFLogs 重放、`ProcScript*` 与 `SequenceRotationHost`，只做重放不进 fitness。
- `Dataset/` — 参考循环行形状与死亡/停手类型。
- `DeathRecovery/` — 死亡恢复矩阵：boss × 死亡时点 × 目标数，评估恢复门禁与报告。
- `Diagnostics/` — `p2-diag` 闭环复现与报告（读 labels + 既有模型，不训练）。
- `Episode/` — episode 分区、套件、轨迹、配对统计；`TrainingPerturbation`（训练世界扰动，评估路径永不构造）。
- `Export/` — `PolicyBundle` 与 schema 哈希。
- `Facts/` — 事件级保真度（`fidelity` 子命令与 runner）。
- `Fflogs/` — FFLogs v2 网络通道与草稿；`ReferenceCadence` 是参考 GCD 中位数的唯一来源。
- `Kpi/` — 五原则 KPI 采样环与计算器；子目录 `Reference/`（参考侧）、`Thresholds/`（相对门槛）、`Gate/`（只读门禁）。
- `Learned/`、`LearnedCeiling/`、`LearnedLabels/` — 学习策略线的特征、标签括号判定与上限聚合（只读评估）。
- `Pi0/` — π₀ 闭环：候选词表、违规监视、bootstrap 汇总与 `p2-diag` 用的单副本重放。
- `Policy/` — 策略宿主谱系：即时威力贪心的复现（`GreedyReplicaRunner`，`eval greedy` 的对照基线）。
- `RRead/` — `rread` 读数命令与比值统计。
- `StateInjection/` — 前缀代价实验（`PrefixCostCommand`）：注入状态后重放，量同一决策的代价。
- `TwoLayer/` — 两层架构闭环：L1 贪心执行层宿主（world → `BardStateProjector` → 精确即时收益）、单副本重放、`eval two-layer` 报告（schema `two-layer-v1`）、反事实 DAgger 训练（`two-layer-train`）与模型位策略评估（`--directive=model`）、`eval window-option`（研究命令，需 `--allow-research`：把某组 Release 位按到队伍窗口再放行的配对 ΔR 标定，schema `window-option-v1`；结论见 negative-results §101）；`BardTwoLayerRotationHost` 是**生产形状**的两层宿主（包 `BardTwoLayerResolver`，控制层与约束集由调用方共享），`eval two-layer-shadow`（schema `two-layer-shadow-v1`）用它跟旧链做影子对照。

## 新职业复用边界

已抽到公共工程、写新职业训练器时直接引用：

- `CombatRoutine.Training` 的 `Host/` — `WorldExecutionHost`、`WorldFramePump`（100ms 步进、同帧多次求值）、`RepositoryRoot`、`EpisodeSplit`/`EpisodeTraceWriter`/`PairedStats`。
- `CombatRoutine.Training` — `FidelityProfile`（DoT/自动攻击/认证 buff 的可注入事实）、事件记录、保真测量/严格匹配/施法账本/认证、`CsvTable`、`WeightsJson`。
- `Contracts` 的 `Timeline/` — 时间轴解析与通用查询（`TimelineScheduleReader`、`CombatTimeline`）。

仍留在本工程、新职业需要自备或另抽的部分：

| 层 | 内容 | 新职业处理 |
|---|---|---|
| 包适配 | `BardEpisodeRunner`、`PolicyRotationHost`、`HandwrittenBardRotation`、`TwoLayer/BardTwoLayerRotationHost` | 换成该职业的 rotation host 与状态投影 |
| 场景 | `EpisodeScenario(s)`、`TrainingWorld`、`Learned*ScenarioGenerator`、`DeathScheduleFactory` | 按职业重写场景与分区 |
| 指标 | `Kpi/**`、`Facts/FidelityThresholds`、`Kpi/Gate` | 复用采样/报告骨架，替换动作与状态口径 |
| 数据 | `Fflogs/**`、`Dataset/**`、`Commands/ReferenceKpiCommand` | FFLogs 通道可复用，事件到职业语义的映射要重写 |
| 命令 | `Commands/**`、`Diagnostics/**`、`Pi0/**`、`Policy/**` | CLI 骨架可抄，实验命令按职业删减 |

再往下拆的收益已经很低：`EpisodeSuite`/`LeadTimeAnalyzer`/`TrainingPerturbation` 都直接依赖 `BardState`/`BardActions`，抽成接口只会把职业类型塞进公共层。新职业训练器应以本工程为模板复制命令与场景，而不是追求一个能配置出任意职业的通用训练器。

## 核心规则与不变量

1. **Profile 门禁**：`TrainingWorld` 初始化必须通过 `Profile.RequireDeployable`；研究口径必须给 `--allow-research`；`tableHash` 不匹配拒绝启动。
2. **严格确定性**：同 seed 两次运行逐位一致；世界内部不用 `System.Random`；100ms 一步、同帧求值两次。
3. **场景分区**：`Training`（11 场轮换）、`Selection`（5 场固定，唯一跨代尺子）、`HeldOut`（mix5..8，永不参与选优）、`Death`。
4. **目标函数**：`ObjectiveValue = TotalPotency / max(1, ActiveMs) × 120_000`（每 120 秒原始总威力），无塑形项；`Aggregate` 只按场景权重平均，不二次折算。
5. **跨代选优**：仅用 `Selection()`；0.3% 以下视作噪声不作结论；`--ruler` 需 95% 置信下界 > 0 才晋升。
6. **Bundle 拒绝**：严格校验候选空间哈希、`BardTuning.Count` 长度与显式哈希。
7. **隔离边界**：禁止在此引用 Simulator；训练器不修改包逻辑，仅调谐参数与生成产物。
8. **评估永不扰动**：`--perturb` 仅 `train` 生效；任何评估命令传入均返回退出码 2。
9. **队友 Buff**：全局统一为 `SimulatedPartySpec.Default`（每 120s 窗口 [5s, 25s) 增伤 ×1.15），无分副本改写。
10. **保真度规则**：
    - 直伤 `SourceId` 记录动作 ID；DoT 记录状态 ID（`1200`/`1201`）；汇总必须保留未配对列表。
    - 自比自控制臂传 `bossActorId: 0`；多目标按 actor 路由至主目标、`boss2` 与小怪槽（三格）。
    - 匹配锚定施法时刻（`DamageAnchorMs = 2000`）；buff 止边综合考量时长与绝对时刻。
11. **不支持的开关**：`--plans`、`--dot-pricing`、`--policy` 等传入即抛 `NotSupportedException`，负结果与读数详见 `docs/ai-acr/negative-results.md`。

## 常用命令与关键参数

```powershell
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Release -- train --generations=200 --population=24 --opener=3g100 --out=artifacts/bard-ai/genome-plan.json
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Release -- eval --weights=artifacts/bard-ai/genome-plan.json --suite=selection
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Release -- eval kpi --allow-research --tag=a1 --json=artifacts/reports/kpi/a1.json
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Release -- death-recovery --allow-research --out=artifacts/reports/death-recovery
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fidelity --fight=lindwurm
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval two-layer --allow-research
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll two-layer-train --teacher=g1 --sets=reference,reference-101 --copies=5
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval two-layer-shadow --allow-research
```

- `death-recovery`：3 boss × 8 死亡时点 × 1/2 目标。五档真实门禁：① `death-edge`（死亡/复活各 1 次）；② `recovery-incomplete`；③ `recovery-over-budget`（120s 预算内完成）；④ `burst-held`（爆发锁释放）；⑤ `reopened-burst`（`BurstJustOpened` 时 `reopenedBurst == 0`）。30s post/baseline 比值与 `recoveryGcds` 仅为诊断信息，不构成门禁。
- `--suite=train|heldout|selection|reference|death`：`eval --suite` 按场景并行（`--threads`）。
- `--weights=path`：必须为 10 维 `BardTuning` 基因组。两层不消费其中的搜索项，这个开关只影响 `BardDamageModel` 的读数权重。
- `--song-plan=off|auto`：只剩恢复期续歌的含义（`auto` = 复活后按歌循环的下一首续）。开窗时机由 L2 的十位决定；没有 `--window-plan`，`--beam-depth`/`--beam-width`/`--ogcd-per-slot`/`--gcd-branches`/`--candidate-prior`/`--force-window-ms` 传入即抛 `NotSupportedException`。
- `--fail-below=<score>`：`eval` 门禁，低于阈值返回退出码 1。
- `--lead-time`：打印决策提前量分析并输出报告。
- `--target-burst-gcd=<2..16>`：只给"双团辅落在第几个 GCD"这个**期望**，不请求固定序列——具体打哪个动作、每拍打什么仍由 L1/L2 算（与 `--opener=` 是两条独立的路，后者跑的是离线对照用的固定序列）。
- `--party-shift-ms=<毫秒>`：把队友的爆发窗与支援窗一起平移，用来问"这套起手适合哪支队伍"。它只改 `PartyBuffDamage`/`ExpectedDamage`，不改 `TotalPotency`（自己的原始威力与队伍相位无关）。
- `--opener-potion=on|off`：起手这一段喝不喝爆发药。`off` 压满第一个爆发窗（目标拍起 8 拍），第一瓶落到下一个窗头。

## 退出码

- 0：执行成功且通过门禁。
- 1：执行完成但门禁未达标。
- 2：用法错误、参数非法或数据缺失。
