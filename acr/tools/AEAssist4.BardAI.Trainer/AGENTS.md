# AEAssist4.BardAI.Trainer — 诗人离线训练、评估与验收

离线无头训练、评估与验收工具：将 `SimulatedCombatWorld` 与 Core 生产调度器（`CombatScheduler` + `CombatFramePublisher`）对接。通用世界推进、执行宿主与仓库根来自 `acr/tools/AEAssist4.CombatRoutine.Training` 的 `Host/`。产物落 `Output/Tools/BardAI.Trainer/`。

工程依赖：宿主侧引用 `AEAssist4`、`Simulation`、`Simulator.Mocks`、`Contracts`、`ImGuiEx`；ACR 侧引用 `BardAI`、`BardAI.Research`、`CombatRoutine.Training`、`JobPack.Bard`、`JobPack.Machinist`。禁止引用 `AEAssist4.Simulator` WinExe，不修改生产包逻辑。

## 直属类型

`Program`（CLI 分发）、`TrainingWorld`、`BardEpisodeRunner`（含 `TrainerRotation`）、`EpisodeResult`、`EpisodeScenario`、`EpisodeScenarios`、`HandwrittenBardRotation`、`PolicyRotationHost`、`AoeHandling`、`AoeHandlingScope`、`SingleTargetScope`、`ChargeReading`。

## 目录

| 目录 | 职责 |
|---|---|
| `Acceptance/` | 无头端到端验收：`AiRunCheck`（`ai-run` 六阶段验收）、`CombatRunCheck`、`BardSmokeCheck`、`BardScenarioController` |
| `Commands/` | CLI 解析（`CliOptions`）与 `baseline` / `eval` / `run` / `trace` / `fflogs-benchmark` / `facts-export` 子命令 |
| `Scenario/` | `eval scenario`（`scenario-v1`）、`ScenarioRunner`、`RoutineHost`（`IPolicyProvider` 注入点）及 `--paired` 配对判决（`paired-v1`） |
| `Search/` | `search run`（`coordinate` / `discrete` / `cmaes`）、`SearchSpace`（`bard-search-space-v1`）、`ChampionLoop`、自对弈（`LeagueStore` / `PfspSampler` / `SelfPlayMatch` / `PrincipleGate`）与 `search genome` |
| `Solver/` | `solve response`：`WindowPlacer`、`ResponseSolveCommand`（写 `bard-response-v1`）、`AxisFileWriter` |
| `Analysis/` | 只读研究子命令：`analyze deviation|apex|apex-shadow|headroom|priority-facts|priority-model|gene-miner|death-loss|inventory|gaps|opportunity|dot-refresh|dot-ledger` 与 `search table` |
| `Kpi/` | 五原则 KPI 采样与计算；`Reference/`、`Thresholds/`、`Gate/` |
| `DeathRecovery/` | 死亡恢复矩阵（boss × 死亡时点 × 目标数）与五档门禁 |
| `Facts/` | 事件级保真度子命令 `fidelity` 与重放 runner |
| `Benchmark/` | FFLogs 重放、`ProcScript*`、`SequenceRotationHost`（只重放不进 fitness） |
| `Fflogs/` | FFLogs v2 下载/导入命令（`fflogs-v2-*`）与参考 GCD 节拍 `ReferenceCadence` |
| `Dataset/` | 参考循环行形状与死亡/停手类型 |
| `Episode/` | 分区、套件、轨迹、配对统计与 `TrainingPerturbation` |
| `Genome/` | 结构基因 `StrategyGene*` / `StrategyGenome*` 搜索空间（离线探索，生产不读） |
| `Observability/` | 只读逐帧观测装配（`EpisodeObservability`、`ObservabilityReadings`） |

## 规则与不变量

1. **Profile 门禁**：`TrainingWorld.Configure`（由 `Program.Main` 调用）要求通过 `Profile.RequireDeployable`；研究 profile 须显式传 `--allow-research`，`tableHash` 不匹配直接拒绝启动（退出码 2）。
2. **严格确定性**：同 seed 两次运行逐位一致；禁用 `System.Random`；事件驱动停点推进，每个停点求值一次。
3. **场景分区与起手**：`Training`（11 场轮换）、`Selection`（5 场固定）、`HeldOut`（mix5..8）、`Reference`（`lindwurm` / `m1s` / `m2s`）、`Phase`（8 场相位压力）、`Death`（死亡网格）。`--opener=none|2g100|3g100|4g100` 默认 `none`，其余为离线对照臂。
4. **目标函数**：`ObjectiveValue = RatedPotency / max(1, ActiveMs) × 120_000`，`RatedPotency = Σ 威力 × 增伤倍率 × e`（直伤取结算帧率、DoT 每跳取施加快照率），无塑形项，口径见 [`objective-v4.md`](../../docs/contracts/objective-v4.md)。
5. **配对与搜索边界**：策略判决看逐副本配对 Δ + 符号检验；搜索产出仅为提案，不落模型权重文件，决策出口为包外 `IPolicyProvider`。
6. **评估隔离**：评估永不扰动（命令行不提供 `--perturb`，传入退 2）；队伍增益统一为 `SimulatedPartySpec.Default`（120s 周期 `[5s, 25s)` 增伤 ×1.15）。
7. **保真口径**：直伤 `SourceId` 记动作 ID，DoT 记状态 ID（`1200` / `1201`）；自比自控制臂传 `bossActorId: 0`；直伤匹配锚定施法时刻（`DamageAnchorMs = 2000`）。
8. **未知参数拒绝**：`eval` 仅接受 `kpi` / `kpi-reference` / `kpi-thresholds` / `scenario`（`Program.KnownEvalSubcommands`），未知子命令或非法参数统一返回退出码 2。`--verify` 与 `--regret` 在 `eval` 侧返回退出码 2（`Program.Main` 内的 `options.VerifyDecisions || options.RegretLimit > 0` 判断），仅 `search run` 接受 `--verify=<set>` 与 `--regret=<path>`。

## 常用命令与退出码

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll ai-run
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval scenario --allow-research
dotnet run --project acr/tools/AEAssist4.BardAI.Trainer -c Release -p:Platform=x64 -- eval kpi --allow-research --json=artifacts/reports/kpi/a1.json
dotnet run --project acr/tools/AEAssist4.BardAI.Trainer -c Release -p:Platform=x64 -- death-recovery --allow-research --out=artifacts/reports/death-recovery
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll facts-export --out=artifacts/codegen/facts.json
```

- `ai-run [--config=Debug|Release] [--acr-dir=<path>]`：六阶段无头验收（自由/关爆发/关 DoT/禁用技能/定时抑制/倒计时开怪）。
- `death-recovery`：3 boss × 8 死亡时点 × 1/2 目标，五档门禁（`death-edge`、`recovery-incomplete`、`recovery-over-budget`、`burst-held`、`reopened-burst`）。
- 观测层只读（`Observability/ObservabilityReadings.cs`），门禁校验 `songLapse = 0ms/0`。
- 退出码：`0` 成功且通过门禁；`1` 运行完成但门禁未达标；`2` 用法错误、参数非法或数据缺失。
