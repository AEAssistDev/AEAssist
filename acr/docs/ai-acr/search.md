# 自主搜索、自对弈与应对轴求解

`acr/tools/AEAssist4.BardAI.Trainer/Search/` 与 `Solver/` 提供无外部参考依赖的离线策略探索与应对轴求解；离线时限前瞻搜索与封存门位于 `acr/tools/AEAssist4.BardAI.Research/Planning/`（`PlanDeadlineSearch`、`PlanSealedGate`）。

搜索比较对象为**当前冠军自身**（同世界、同 parse、同副本轴配对），仅调整 `SchedulePlan` 与 `BardPolicyParameters` 策略数据，不改闭式估值。

## 可搜索旋钮闭集（`Search/SearchKnob.cs`）

15 项编译期枚举闭集（不走 JSON 路径写入；`SongCutRetryMs` 不在闭集内）：

| 旋钮名 | 落点 | 形状范围 |
|---|---|---|
| `song-cut-lead-first-ms` / `-second-` / `-third-` | `SchedulePlan.SongAxis[0..2].CutLeadMs` | `[0, 45000]` |
| `song-cut-weave-lead-ms` | `BardPolicyParameters.SongCutWeaveLeadMs` | `[0, 2000]` |
| `burst-step-skip-grace-ms` | `BardPolicyParameters.BurstStepSkipGraceMs` | `[0, 10000]` |
| `burst-head-offset-raging` / `-battle-voice` / `-radiant-finale` / `-barrage` | `SchedulePlan.BurstHead[0..3].GcdOffset` | `[0, 3]` |
| `weave-slot-raging` / `-battle-voice` / `-radiant-finale` / `-barrage` | `SchedulePlan.BurstHead[0..3].WeaveSlot` | `[0, 1]` |
| `apex-raging-remaining-ms` / `apex-raging-cooldown-ms` | `SchedulePlan.ApexHold` 两项时间门槛 | `[0, 30000]` |

空间配置见 [acr/config/README.md](../../config/README.md)（`search-space.json` 默认 7 维；`search-space-burst-head.json` 供 `discrete`；`search-space-burst-head-ranges.json` 供 `cmaes`）。

## 优化器与两道闸（`Search/SearchCommand.cs`）

1. **`--optimizer=coordinate`（默认，`Search/ChampionLoop.cs`）**：逐旋钮逐候选值构造装配（指纹不变记 `assembly-unchanged` 跳过，不耗预算）：
   - **第一道闸（拟合集，默认 `reference`）**：`median ΔRatio > 0` 且双侧符号检验 `p <= 0.05`（`ChampionLoop.Alpha`）。
   - **第二道闸（确认集，默认 `reference-101`）**：`median ΔRatio >= 0` 且负向副本数 `<=` 正向副本数。
   - 同旋钮取拟合集中位 Δ 最大者（并列留先声明者）；整轮无接受即 `converged`。
2. **`--optimizer=discrete`（`Search/GenomeSearchCommand.cs`）**：离散维笛卡尔积枚举（上限 `--max-points`，连续维钉在起点），按 `eval --suite=` 同口径 `ObjectiveValue` 排序，输出冠军 `PolicySnapshot` 与可选 `--select` 配对读数。
3. **`--optimizer=cmaes`（`Search/CmaEsOptimizer.cs`）**：对整数区间/连续维执行 CMA-ES（离散维钉在起点），其余与 `discrete` 同口径。

```powershell
# 坐标下降 + 事后核对（--verify 只报告不回灌）
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll search run `
  --space=acr/config/search-space.json --generated-on=YYYY-MM-DD `
  --copies=20 --threads=8 --budget=80 --verify=reference-102 `
  --log=artifacts/search/champion-log.jsonl --champion-out=artifacts/search/champion.json

# 离散格点搜索
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll search run --allow-research `
  --optimizer=discrete --space=acr/config/search-space-burst-head.json `
  --generated-on=YYYY-MM-DD --max-points=4096 --fit=selection --select=reference-101
```

必填 `--generated-on=YYYY-MM-DD`（禁读墙钟）。退出码：`0` 跑完（不论是否接受）；`2` 参数/空间/数据错误或封存集传入 `--fit`/`--select`/`--verify`。

## 账目与反过拟合护栏

`--log` 写 JSONL：每行 `kind: trial`（`round`/`knob`/`value`/拟合与确认中位、p、负向数/`decision`/`reason`/起止指纹），末行 `kind: summary`（总评估数、`converged`、冠军旋钮值、`skippedKnobs` 与可选 `verify` 段，未跑项写 `null`）。

- **数据隔离**：`SearchCommand.Request.GuardSet` 拒绝 `reference-102` 与 `heldout-*` 参与 `--fit`/`--select`。
- **接受 ≠ 生产采纳**：进入 `SchedulePlan.Default` 须同时过三集 20 副本配对（[tuning.md](tuning.md)）、`eval kpi` 安全硬项与可解释机制核对。
- **口径纪律**：跨轮 `accepted` 中位 Δ 不可累加，不可与 FFLogs `R` 相加；`--paired-allow-same` 冠军自比必须为 `0`；禁止按副本 ID 特判。

## Regret 排序与自对弈联赛

- **`--regret=`（`Search/RegretProposal.cs`）**：按动作将 `analyze deviation`（`m4-deviation*`）映射至对应旋钮，仅重排坐标下降顺序（不否决旋钮、不生成值、不改判据；无对应旋钮动作列为 `unexplained`）。
- **`--self-play=on`（`Search/SelfPlayRound.cs`、`SelfPlayMatch.cs`、`HardSetBuilder.cs`）**：须配 `--league=<dir>`（只增不改）；按 PFSP `w_i ∝ (1 − winRate_i)²` 抽对手，单场四道门全过方接受（任一被拒回退起点）：
  - **G1 威力**：`ΔPolicyPotency` 不劣；
  - **G2 严窗伤害**：`median ΔPolicyDamageDealt > 0`；
  - **G3 原则门（`PrincipleGate`）**：六项原则（`resource-waste`/`dot-clip-per-min`/`wasted-burst-ms`/`control-violations`/`burst-covered-gcds`/`burst-window-actions`）均不劣；
  - **G4 困难样本（可选 `search hard-set`）**：从 `analyze deviation` 的 `ForceApplied` 且超噪声线点中取前 N（默认 8），逐点 `ΔPolicyPotency >= 0`。
  - 产物写 `artifacts/self-play/<tag>/`（`matches.jsonl`、`report.md`）。

## 应对轴求解（`Solver/ResponseSolveCommand.cs`）

`solve response` 产出 `bard-response-v1`（默认目录 `acr/config/responses/`，账目 `artifacts/search/response-<axis>.jsonl`），分两段：

1. **窗位段**：`WindowPlacer.Candidates` 生成不跨 `Untargetable`/`Invulnerable`/`ActionLocked`/`PlayerDead`、不越界、不重叠的候选窗（首条恒为原轴）；装配固定出厂，`AxisEvaluator` 以 `ΔPolicyPotency` 过拟合/确认两闸（`--party=follow` 使支援窗对称跟随候选轴）。无过闸则保留原轴窗。
2. **装配段**：锁定第一段轴文件跑 `ChampionLoop`（`--no-solve-assembly` 可关）。

防泄露切分：未传 `--select` 时自动从拟合集以 `+copies` 偏移切出确认集，区间重叠退 2；开发集为 `ScenarioConstants.SolvableSets`（`reference`/`reference-101`/`reference-102-dev`）。仅当 `窗位过闸 || 装配有接受项` 时写出应对轴文件。
