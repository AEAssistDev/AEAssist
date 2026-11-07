# 窗口蓄力与教师改造计划（2026-11-07）

> 回答什么问题：从 2026-11-07 的 top-20 对比出发，先修哪几条、每条怎么验收、什么时候算关掉。
> 读者：维护 `src/AEAssist.ACR.BardAI/**` 与 `tools/AEAssist4.BardAI.Trainer/**` 的人。
> 不回答什么：五条原则与指标定义见 [evaluation.md](evaluation.md)，负结果见 [negative-results.md](negative-results.md)，当前读数见 [readings.md](readings.md)。

> 这不是目标架构文档。它只记录“现在做哪几步、按什么顺序、每步的停止条件”。
> 目标态仍是 [target-architecture.md](target-architecture.md) 的 facts / thresholds / prices / value / solver 五层。

## 0. 起点与目标

### 0.1 起点读数（2026-11-07，当前构建）

| 轴 | 原始 `aiRatio` | drop-compensated | AI dot | 备注 |
|---|---:|---:|---:|---|
| lindwurm | 1.0316 | **0.990** | 94.5% | dot 低于 95% 硬线 |
| m1s | 1.0410 | **1.007** | 97.7% | 打平 |
| m2s | 1.0430 | **0.971** | 100% | 低 2.9% |

`eval kpi --suite=reference`：126 行，pass 22 / below-mean 6 / **regression 23** / skip 75。

关键回归（不是全部）：

- `burst-window-actions`：lindwurm 11 vs 1.6，m1s 21 vs 2.15，m2s 13 vs 5.05。
- `own-buff-align-share`：0.6589 / 0.4167 / 0.4337 vs 0.7709 / 0.7449 / 0.7313。
- `dot-uptime` lindwurm 0.951282 vs 0.988038（硬线 0.95，刚好擦线）。
- `resource-waste`：PP 26 / 50 / 51 发（0/1 层居多），Apex 0。
- `refulgent-proc-waste`：10 / 17 / 99。
- `dot-clip-per-min`：lindwurm caustic 14.29 / storm 12.70，m1s caustic 12.28。

### 0.2 要达成的结果

| 指标 | 目标 | 判据 |
|---|---|---|
| drop-compensated `aiRatio` | 三场 ≥ 1.00 | `fflogs-benchmark` 三轴 |
| 原始吞吐 | 跌不超过 2% | 同构建、同 20 拷贝 |
| KPI regression 数 | 只作观察，不设阶段目标；P2 通过后才定数值门 | `eval kpi --fail-on-regression` |
| PP 低层浪费 | ≤ 5 发/场（**三子集已达成**：2/4/0） | `resource-waste` |
| `burst-window-actions` | 至少减半 | 逐窗明细 |
| 控制违规 | 0 | `control-violations` |
| **守护项** lindwurm `dot-uptime` | ≥ 0.95（现 0.951，擦线）；任何改动不得跌破 | `eval kpi` 的 `dot-uptime` |
| **守护项** 三场原始吞吐 | 不低于三子集读数 78 000 / 105 000 / 92 565 的 −0.3% | `fflogs-benchmark` |

补偿后 `aiRatio` ≥ 1.00 现在只有 m1s 达成（三子集后 0.996 / 1.020 / 0.978）；lindwurm 与 m2s 还差 0.4% 与 2.2%。

**KPI 只作门与选模型准则，不进训练目标**（[evaluation.md](evaluation.md)：指标做门不进目标，否则门自证）。KPI regression 数此前写的 23→≤10→≤5→0 没有负责的阶段，已删。

任何 < 0.3% 的 R 变化视为噪声，不据此选模型；每次只改一层，用 `--against` 做配对。

> 量级提醒：P0-1 三子集合计只带来约 0.5%–1.2%。这与世界保真误差（见 [open-gaps.md](open-gaps.md)）同量级，所以任何宣称 < 0.3% 的收益都不立项。

## 1. 根因链（按可修性排序）

1. **L1 是单帧精确收益贪心，没有“等”的时间价值。** 它只算这一发相对下一发填充的即时差，算不到“现在交掉 Apex，下一次窗里少一发 700”。这是结构性根因，P2 才彻底解决。
2. **已有的资源门没有被 L1 调用。** `BardApexGate` / `BardPitchPerfectGate` / `BardHeartbreakGate` / `BardDotRefreshGate` 只在 `BardPlanningKernel.CandidateActions` 里；生产 L1 走 `GreedyCandidates.Collect`，只调了 `BardSongCutGate` 与窗外开关门。结果是 L1 能打 0 层 PP、军神期碎心箭、窗外 Apex。这是 P0 的第一刀，低成本、可回退。
3. **L2 看不见窗口，也看不见自己 hold 的后果。** `DirectiveFeatures` 只有队伍窗口（120 秒固定相位），没有 Raging/Battle Voice/Radiant Finale 剩余、距下次 Raging、充能、HawksEye 剩余、Encore ready；`DirectiveFeatures.Build` 又永远按 `ReleaseEverything` 构建，模型看不到“按住之后 L1 会选什么”。
4. **教师只在参考动作前 1.4 秒内 hold。** `ReferenceDirectiveProvider` 的 lookahead 是 GCD 1400 ms / oGCD 800 ms，找不到就 `ReleaseEverything`；它从不为了 10 秒后的窗口提前蓄。学生自然学到“默认放行”。
5. **选择模型用的是 free-dummy 吞吐 R。** 它奖励多打，不奖励打对窗口；于是模型分数可以高于 G1 上界（1.1053 vs 1.0347）而 KPI 更差。
6. **训练默认值可能泄漏（已核查并修掉）。** `TwoLayerTrainCommand` 原默认 `sets = [HeldOutSet]`、报告不写 `sets`。2026-11-07 核查：入包模型与 `artifacts/two-layer/directive-policy-imitation2.txt` 逐字节相同（SHA256 `856D4BFF…`）；`directive-dataset-imitation2.jsonl` 10 段的末时刻 384/385/401/414/402 s 与 517/510/506/519/506 s，对得上 `reference` rank1–5（384–414 s）与 `reference-101` rank1–5（506–520 s），**对不上** `reference-102`（467–546 s）。用 `--sets=reference,reference-101 --copies=5 --teacher=g1 --epochs=120` 重训：每段行数与末时刻几乎一致（±1 s、±数十行），但模型与数据集哈希**不**逐字节相同（`1A60E06E…` ≠ `856D4BFF…`），说明 imitation2 之后教师/门/L1 已经变过（P0-1 三子集门就是其一）。结论：留出集未泄漏（按段时长对得上），但 imitation2 不能按当前代码逐字节复现。代码已改：默认 sets=`TrainSets`；报告新增 `Sets`（集合+排名）、`HeldOutInTraining`、`FeatureLength`、`FeatureHash`、`ModelHash`、`DatasetHash`；训练里含留出集时在 stderr 告警。
7. **文档读数与包内模型对不上。** 同权重今天 1.1053/1.0062/1.0117，docs 表 1.0411/0.9463/0.9517；包内模型在 docs commit 之后变过。先以“同构建 fresh 读数”为准。

## 2. 三层设计（与用户 2026-11-07 讨论一致）

### 第 1 层：硬不变量（规则，只删候选，不强制动作）

- 控制违规 0、DoT 不因补缺口而掉、proc 不因覆盖而丢。
- **SV 上限 100 是硬上限；“不溢出”不是。** 80 只是 Apex 可用门槛。
- 溢出预算：`overflowCost = wastedSV × 7` 威力；整场预算 `220 威力 / 10 分钟`（约 31 SV/10min）。只有 `windowGain > overflowCost` 且预算未超时才等；SV=100 时只在窗口 2–3 秒内等。
- 例外只能是安全/恢复（`BardSafetyPolicy`），且必须能被 KPI 追到。

### 第 2 层：战术蓄力（参数/门，先规则后学习）

- 资源门：Apex、Pitch Perfect、Heartbreak、Iron Jaws 续期。
- 窗口门：Apex/Blast/Resonant/Heartbreak/Rain 在窗口前 `ReserveHorizonMs` 内不进候选域。
- 参数（先常量，后 `BardTuning`/独立 `BardHoldSettings`）：`ReserveHorizonMs`、`ApexMinSoulVoice`、`PitchPerfectMinStacks`、`HeartbreakReserve`、`IronJawsHoldMs`、`EncoreHoldMs`、`OverflowBudgetPotencyPer10Min`。
- 每条门都要有：on/off、teacher-only、sunset 三个开关；默认关闭新门时行为逐位不变。

### 第 3 层：价值（最终解）

- L1 叶节点加 `WindowOptionValue`：`现在交 vs 留到窗口`的期望差；`V` 用拟合值迭代或前缀重放标定。
- 到那时教师退成“只生成训练数据”，不再决定线上行为。

## 3. 开发阶段

### P0-1 把已有资源门接进 L1（全门负结果；三子集保留）

- 全门做法：在 `GreedyCandidates.Collect` 的候选循环里接入 `BardBurstAnchor.MayOffer`、`BardApexGate.ShouldOffer`、`BardPitchPerfectGate.ShouldOffer`、`BardHeartbreakGate.ShouldOffer` 与 `BardDotRefreshGate.ShouldOffer`（只对敌对目标）；不改估值、不动 L2/模型。
- 读数（同构建、20 拷贝）：KPI 从 22/6/23/75 变为 **27/3/21/75**，PP 浪费 26/50/51 → 1/2/2，DoT clip 26.99/23.17/14.82 → 3.09/3.12/7.83，own-buff 0.659/0.417/0.434 → 0.718/1.0/0.812；但 `burst-window-actions` 11→14、21→23，`dot-snapshot-net` lindwurm 670.6→184.2、m1s 900.4→377.7。
- `fflogs-benchmark`：lindwurm 76 125（aiRatio 1.012，compensated 0.972），m1s 100 115（1.005，0.972），m2s 88 205（1.001，0.932）；三场都低于基线 77 580 / 103 695 / 91 915（0.990 / 1.007 / 0.971）。Apex 在全部窗口 0 发。
- 隔离：保留部分门仍低（Apex+DoT 75 650/98 960；去掉窗门 76 110/100 160/87 755）；**全部候选门撤掉后逐位回到 77 580 / 103 695 / 91 915**，证明损失来自候选域删动作，不是 Apex 计价或 DoT 例外。
- 结论：与 negative-results §92 同类——候选域等待门在自由轴间距上净负；KPI 对齐改善不足以补偿被删掉的施法。代码已 `git restore` 回基线，不发布。
- 回退：全门四个文件（`BardBurstWindow.cs`、`BardDotRefreshGate.cs`、`BardExpectedGain.cs`、`GreedyCandidates.cs`）恢复 HEAD。
- **三子集复测（2026-11-07 16:00，保留）**：只接 `BardBurstAnchor.MayOffer` + `BardPitchPerfectGate.ShouldOffer` + `BardHeartbreakGate.ShouldOffer`，不接 Apex/DoT 门。
- **Apex 子实验（负，已回退）**：在三子集上再加 `BardApexGate.ShouldOffer` 并把 SV 存量改成基础 `7 × soulVoice` 计价，lindwurm 掉到 76 045（aiRatio 1.011），低于子集 78 000；Apex 门仍不接。`fflogs-benchmark`：lindwurm 78 000（基线 77 580；aiRatio 1.037，compensated 0.996），m1s 105 000（103 695；1.054，1.020），m2s 92 565（91 915；1.051，0.978）；三场原始与补偿都比基线高（lindwurm/m2s 补偿仍 <1）。KPI 总数仍 22/6/23/75，但 PP 浪费 26/50/51 → 2/4/0，m1s burst 21→18、own-buff 0.417→0.5625；lindwurm/m2s 窗口与 own-buff 未改善。`eval two-layer` 入包模型 5 拷贝从 1.1053/1.0062/1.0117 升到 **1.1251/1.0160/1.0334**（非默认 artifact 模型；默认 artifact 模型下 R 会假跌到 0.87，不能拿来判）。结论：**保留三子集**，它证明资源门不是全负，前提是只挡“会把存量交出去”的三类，不挡 Apex/DoT 这类高价值窗口动作。

### P0-2 加窗口前蓄力门（`BardWindowReserve`）——取消

- 原计划：用 `PlannerState` 的 `RecastGroups` + `SelfStatuses` 算“距下次可开窗还有多久”；只挡 Apex/Blast/Resonant/Heartbreak/Rain，窗口前 6–8 秒内挡。
- 取消理由：P0-1 已证明“候选域删动作”换 KPI 对齐是净负；negative-results §92 还记录过同一形状的 `BardAlignmentGate`（预测三增伤同时挂上，PP 无效应，Apex/Blast 越等越差，32 seed −1.691%）。按 free 轴重试同一形态只会得到同一结论。
- 若以后仍要保留窗口前蓄力，必须先有 P2 的 `WindowOptionValue`，让“等”的价值进入 L1 叶节点；否则不写硬门。

### P0-3 L2 特征补窗口（不改模型结构）

- 加 7 维：Raging 剩余、Battle Voice 剩余、Radiant Finale 剩余、距下次 Raging、Bloodletter/Heartbreak 充能、HawksEye 剩余、Encore ready。
- `DirectiveFeatures.Length` 34 → 41；`DirectiveNet.InputCount` 与模型文本头同步；旧模型拒绝加载并给出明确错误。
- 训练时特征按“教师当前位图”构建，不再永远 `ReleaseEverything`；保留一维“全开 vs 当前”的 gain 差。
- 重训 G1 教师；KPI（`burst-window-actions` + `own-buff-align-share` + PP waste）只作**选模型的门**（候选必须不劣于入包才有资格比 R），不进训练损失。
- 验收：`own-buff-align-share` 三场 ≥ 0.75；`burst-window-actions` 再减半。

### P1 教师与训练

- `ReferenceDirectiveProvider` 的 fallback 改为“按下一使用时间排程”：对每个 Release 组算下次该用时间，窗口前 `PoolHorizonMs` 内标 hold，否则 release。
- 采样每次决策都采，权重按“距窗口远近”；不再 1 秒一次、权重全 1。
- cf 改多 bit/组级探针 + 真实 `FightSchedule`；`minDelta` 按 KPI 灵敏度标定；成本上限先算清。
- `TwoLayerTrainCommand` 默认训练集改 `TrainSets`，报告写 `sets`、`featureHash`、`modelHash`（**已完成**，见 §1 第 6 条）。
- 文档读数只抄 fresh 同构建读数；包内模型变更必须进 `readings.md` 的日期表。

- **已试（2026-11-07，负结果）**：把无参考动作时的 fallback 从 `ReleaseEverything` 改成“未来 `PoolHorizonMs` 内要用的 Release 组先 hold”，34 维重训。8 秒：R 1.0950/0.9965/1.0033，KPI 24/3/24，burst 17/19/13；3 秒：R 1.1249/1.0144/1.0272，与入包 1.1251/1.0160/1.0334 持平/略低。两者都没有超过入包模型，8 秒还更差；排程窗口本身不是蒸馏瓶颈，问题在“特征按全开构建 + 线性头 + free 轴选模型”。教师代码已回退，保留模型文件作记录。
- **特征同源复测（2026-11-07 16:20，负结果）**：教师采样用教师位图构建特征，模型推理用上一帧位图；重训 34 维 G1，R 1.1147/1.0049/1.0204，仍低于入包 1.1251/1.0160/1.0334，已回退。
- 下一步：只改 fallback 或只改特征构建都不成立；剩余变量是线性 10 头容量、free 轴选模型、以及训练集只用 2 个参考套件。“换选模型准则”已在 §99 试过（6 个候选无一优于入包），不再作为备选；剩下的路只有 P2 离线标定（见下）。

### P2 价值与退役

**P2a 离线标定（已执行：关闭，见 negative-results §101；以下为当时的设计，保留作记录）。**

- 要回答的一个问题：把一发窗口内动作（Apex / Blast / Resonant / Heartbreak）“现在交”换成“留到下一次窗口交”，整场吞吐变化的**配对分布**是多少？
- 与 negative-results §91（存量尾项并终端 = 少打）的区别：§91 是在终端并掉存量；这里是**成对 rollout 量出“等”的价值**，不改候选域、不删动作；线上也只作为 L1 叶节点的加项，不是门。
- 样本设计：对每个训练副本（`TrainSets` 各 5 拷贝）取每个窗口前 `ReserveHorizonMs`（6/8/10 s 三档）内的决策点；对每个决策点做 CRN 配对 rollout，A = 现在交，B = 强制该动作留到下一窗口（只在这个点翻一次，之后沿用基线）；记录 ΔR 及其相对 `overflowCost = wastedSV × 7` 的差。
- 评估用留出集 `reference-102`；训练点只来自 `TrainSets`。
- **停止阈值**：
  1. 配对 ΔR 的中位数（三场合并）< 0.3%（噪声线）→ 关闭 P2，记 negative-results，计划整体收口；
  2. 只在 `TrainSets` 为正、留出集不为正 → 关闭；
  3. 正值但低于世界保真误差量级（见 open-gaps）→ 不上线，只记为“已量化上界”。
- **KPI 只作门**：P2a 的损失不含 KPI；P2b 上线前 KPI 总数只要求不比 22/6/23/75 更差，且 lindwurm `dot-uptime` ≥ 0.95。

**P2b 上线（P2a 通过后才排期）。**

- L1 叶节点 `Exact + WindowOptionValue`；教师只保留“生成训练数据”角色；规则门逐条 sunset（先关 teacher-only，再关线上）。
- 验收：三场 compensated 不低于 P0-1 三子集读数，lindwurm `dot-uptime` ≥ 0.95，控制违规 0；KPI regression 数的目标值在 P2a 结束后据实测写入 §0.2。

### Gate 与 CI 缺口（与 P2 并行，不依赖 P2）

[open-gaps.md](open-gaps.md) 的阻断项原先没有负责阶段，在此排位：

1. **gate 汇总器**：把 `fflogs-benchmark` 三轴、`eval kpi`、`eval two-layer --directive=model`、控制违规合并成一份机读报告并给出一个退出码；目前每次要手工抄四份读数。
2. **CI 在真实 runner 首次实跑** `.github/workflows/gate.yml`：步骤清单以 `docs/combat-routine-release-baseline.md` 的「CI」一节为准；首次实跑的失败按缺口记录。
3. 版更流水线可重放：本次核查已证实 imitation2 无法按当前代码逐字节复现，这是同一缺口的一个实例；训练报告现在带 `Sets`/哈希，是可重放的第一块。

排位：这三条先于 P2b、不晚于 P2a 结束；它们不改变 AI 行为。

## 4. 每次改动的固定流程

1. 只改一层；写清预期影响与回退开关。
2. `dotnet build AEAssist4.sln` 通过。
3. `eval two-layer --directive=model --model=src/AEAssist.ACR.BardAI/Resources/directive-policy.txt --copies=5`（三场）与改动前配对。
4. `eval kpi --suite=reference --thresholds=config/thresholds-7.5.json`；记录 pass/below/regression/skip。
5. `fflogs-benchmark` 三轴；同时看 raw 与 compensated。
6. 结果写回本文“状态”一节；负结果写 `negative-results.md`（只写问题/方法/结果/结论）。

## 5. 状态

| 阶段 | 状态 | 读数/结论 |
|---|---|---|
| 基线（2026-11-07） | 完成 | compensated 0.990 / 1.007 / 0.971；KPI 23 regressions |
| P0-1 资源门接 L1 | **全门负结果；三子集保留** | 全门 compensated 0.972/0.972/0.932；三子集 0.996/1.020/0.978，入包 R 1.1251/1.0160/1.0334 |
| P0-2 窗口前蓄力门 | **取消** | 与 §92 同类负结果；等价值应进 P2，不再删候选 |
| P0-3 L2 特征补窗口 | **负结果，已回退** | 41 维模型 R 1.0949/0.9985/1.0106，KPI 21/5/25；特征变宽但教师标签未变，不发布 |
| P1 教师/训练 | **负结果** | 排程 fallback 8 s R 1.0950/0.9965/1.0033（KPI 24/3/24）；3 s R 1.1249/1.0144/1.0272；特征同源 R 1.1147/1.0049/1.0204；均未超过入包 1.1251/1.0160/1.0334，已回退 |
| P2 前置（Apex 满层/成形窄门） | **负结果，已回退** | 满层计价与三子集逐字节相同（Apex 在 80 层就交掉）；成形窄门 78 155/105 070/92 705，但 snapshot 641.7 BELOW、clip 30.3，m2s own-buff 0.343；见 negative-results §98 |
| P2 前置（KPI 选模型） | **工具已加；无更优候选** | `eval kpi --model=<path>` 已可用；6 个候选都不优于入包，cf6 的 KPI 与入包相同，sched/featfix 更差 |
| P0-1 后调参（碎心箭攒窗 20→30s） | **负结果，已回退** | burst 短口 11/18/13→10/18/11，但 m1s 105 000→104 720、KPI 22/6/23→22/4/25；见 negative-results §100 |
| 训练集核查（2026-11-07） | **完成** | imitation2 训练集 = reference + reference-101 各 5 拷贝，留出集未泄漏；默认 sets 改 `TrainSets`；报告补 `Sets`/哈希；按当前代码重训哈希不同，不可逐字节复现 |
| P2a 离线标定 | **已执行：关闭** | `eval window-option`，三集合×6/8/10 s×5 组，每组 63 配对：Apex 中位 0/均值 +0.008%，其余组 0 或为负，oracle 上界 +0.027%，全部低于 0.3%；见 negative-results §101 |
| P2b 价值上线 | **取消** | 触发 P2a 停止阈值 1 |
| Gate 汇总器 / CI 首次实跑 | 未开始（§3 末节） | 不改变 AI 行为，先于 P2b |

结论：全门（Apex/DoT/窗口类）是“候选域删动作”形态的净负；三子集（诗心/碎心/锚）在真实轴与入包 R 上都正。保留三子集，不再加全门；P1 的三条路线（排程 fallback、特征同源、41 维）与“KPI 选模型”都已负结果，不再重试。P2a 离线标定已执行，中位 ΔR 与 oracle 上界都低于 0.3%，P2 关闭，**AI 训练线按本计划收口**（不再有排期中的行为改动）。剩下的只有不改变 AI 行为的 gate 汇总器与 CI 首次实跑；重新打开训练线需要新的、与 §91/§101 形态不同的假设。

## 6. 不做的事

- 不把整段爆发计划写成硬编码 if；规则只删候选，不强制动作。
- 不用 free-dummy R 单独选模型。
- **不再加全门/窗口类候选等待门。** Apex/DoT/窗口门两次实测净负；只保留已验证的三子集（诗心/碎心/锚）。新增门必须同时过三场 `fflogs-benchmark`、显式 `--model` 的入包 R、KPI 总数，缺一不保留。
- 不在 P0 阶段加新的学习参数；先把“已有的门没用上”这一刀补齐——全门验证为负，三子集验证为正，后续只做输入/训练修正。
- 不因为单场改善就宣称解决；三场 + KPI 全表同时看。
