# AEAssist4.BardAI.Trainer — 离线训练与评估

离线无头训练与评估：将 `SimulatedCombatWorld` 与 Core 生产调度器（`CombatScheduler` + `CombatFramePublisher`）对接，提供 `IActionExecutionHost`。输出 JSON。起手序列由 `--opener=` 选（`none` 为交给策略）。输出目录 `Output/Tools/BardAI.Trainer/`，引用 Core + Simulation + BardAI，禁止引用 Simulator。

## 目录结构

- `Commands/` — CLI 子命令实现类与 `CliOptions`。
- `Benchmark/` — FFLogs 重放、`ProcScript*` 与 `SequenceRotationHost`，只做重放不进 fitness。
- `Ceiling/` — D0 一步改进（`brd-ceiling-v1`），只读评估，不改策略与世界。
- `Interventions/` — 候选观测面快照（`GcdCandidateSnapshot`）与强制决策接缝。
- `Dataset/` — 参考循环行形状与死亡/停手类型。
- `DeathRecovery/` — P2.5 死亡恢复矩阵：boss × 死亡时点 × 目标数，评估恢复门禁与报告。
- `Episode/` — episode 分区、套件、轨迹、配对统计；`TrainingPerturbation`（C5 训练世界扰动，评估路径永不构造）。
- `Export/` — `PolicyBundle`、`CsvTable` 与 schema 哈希。
- `Fflogs/` — FFLogs v2 网络通道与草稿。
- `Kpi/` — 五原则 KPI 采样环与计算器；子目录 `Reference/`（参考侧）、`Thresholds/`（相对门槛）、`Gate/`（只读门禁）。
- `OgcdLoss/` — P4 `ogcd-loss` 统计与分桶报告。
- `Facts/` — B6 事件级保真度（`fidelity` 子命令与 runner）。
- `Decisions/` — D1 决策点数据集与 D2 分层一致率。
- `Structure/` — D6 束搜索结构参数搜索。
- `TwoLayer/` — 两层架构闭环：L1 贪心执行层宿主（world → `BardStateProjector` → 精确即时收益）、单副本重放、`eval two-layer` 报告（schema `two-layer-v1`）、反事实 DAgger 训练（`two-layer-train`）与模型位策略评估（`--directive=model`）；`BardTwoLayerRotationHost` 是**生产形状**的两层宿主（包 `BardTwoLayerResolver`，控制层与约束集由调用方共享），`eval two-layer-shadow`（schema `two-layer-shadow-v1`）用它跟旧链做影子对照。

## 核心规则与不变量

1. **Profile 门禁**：`TrainingWorld` 初始化必须通过 `Profile.RequireDeployable`；研究口径必须给 `--allow-research`；`tableHash` 不匹配拒绝启动。
2. **严格确定性**：同 seed 两次运行逐位一致；世界内部不用 `System.Random`；100ms 一步、同帧求值两次。
3. **场景分区**：`Training`（11 场轮换）、`Selection`（5 场固定，唯一跨代尺子）、`HeldOut`（mix5..8，永不参与选优）、`Death`。
4. **目标函数**：`ObjectiveValue = ExpectedDamage + PartyBuffDamage`，无塑形项；120 秒折算加权。
5. **跨代选优**：仅用 `Selection()`；0.3% 以下视作噪声不作结论；`--ruler` 需 95% 置信下界 > 0 才晋升。
6. **Bundle 拒绝**：严格校验候选空间哈希、`BardTuning.Count` 长度与显式哈希。
7. **隔离边界**：禁止在此引用 Simulator；训练器不修改包逻辑，仅调谐参数与生成产物。
8. **评估永不扰动**：`--perturb` 仅 `train` 生效；任何评估命令传入均返回退出码 2。
9. **队友 Buff**：全局统一为 `SimulatedPartySpec.Default`（每 120s 窗口 [5s, 25s) 增伤 ×1.15），无分副本改写。
10. **B6 保真度规则**：
    - 直伤 `SourceId` 记录动作 ID；DoT 记录状态 ID（`1200`/`1201`）；汇总必须保留未配对列表。
    - 自比自控制臂传 `bossActorId: 0`；多目标按 actor 路由至主目标、`boss2` 与小怪槽（三格）。
    - 匹配锚定施法时刻（`DamageAnchorMs = 2000`）；buff 止边综合考量时长与绝对时刻。
11. **已删除开关**：历史开关（`--plans`、`--dot-pricing`、`--policy` 等）传入即抛 `NotSupportedException`，负结果与读数详见 `docs/ai-acr/negative-results.md`。

## 常用命令与关键参数

```powershell
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Release -- train --generations=200 --population=24 --opener=3g100 --out=artifacts/bard-ai/genome-plan.json
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Release -- eval --weights=artifacts/bard-ai/genome-plan.json --suite=selection
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Release -- eval kpi --allow-research --tag=a1 --json=artifacts/reports/kpi/a1.json
dotnet run --project tools/AEAssist4.BardAI.Trainer -c Release -- death-recovery --allow-research --out=artifacts/reports/death-recovery
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fidelity --fight=lindwurm
```

- `death-recovery`：3 boss × 8 死亡时点 × 1/2 目标。五档真实门禁：① `death-edge`（死亡/复活各 1 次）；② `recovery-incomplete`；③ `recovery-over-budget`（120s 预算内完成）；④ `burst-held`（爆发锁释放）；⑤ `reopened-burst`（`BurstJustOpened` 时 `reopenedBurst == 0`）。30s post/baseline 比值与 `recoveryGcds` 仅为诊断信息，不构成门禁。
- `--suite=train|heldout|selection|reference|death`：`eval --suite` 按场景并行（`--threads`）。
- `--weights=path`：必须为 10 维 `BardTuning` 基因组。
- `--window-plan=off|auto`：开窗时机规划，默认 `auto`。
- `--song-plan=off|auto`：歌轴规划，默认 `auto`（在 `--lookahead=beam --window-plan=auto` 下生效；120s 且窗口在范围内时重唱放浪神）。
- `--fail-below=<score>`：`eval` 门禁，低于阈值返回退出码 1。
- `--lead-time`：打印 B4 决策提前量分析并输出报告。

## 退出码

- 0：执行成功且通过门禁。
- 1：执行完成但门禁未达标。
- 2：用法错误、参数非法或数据缺失。
