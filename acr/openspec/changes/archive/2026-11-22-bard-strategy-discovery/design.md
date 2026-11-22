# 技术设计：策略发现层

## 1 目标形态

本变更把策略发现做成三层可验收的东西，每层只依赖上一层的读数：

| 层 | 产出 | 谁能读 |
|---|---|---|
| 观测层 | trace/eval 的九项读数 | 人、脚本、regret ledger |
| 世界输入族 | `--skill-speed`、逐动作锁、jitter、起手/长度/寿命族 | 场景构造 |
| 基因组 + 发现器 | 基因取值、regret 排行、miner 的条件 | 搜索、蒸馏、生产化 |

原则：**读数先于搜索，搜索先于生产**。任何基因进生产前，必须先有一条「同一 episode 上 rollout 与贪心分开」的 regret 证据。

## 2 观测层

九项读数全部由现有探针与 summary 装配，不新增世界状态：

| 读数 | 数据来源 | 定义 |
|---|---|---|
| `songLapse` | 歌切换事件 | 每次「上一首到期 → 下一首落地」的毫秒差；按切点分组（`WM→MB`、`MB→AP`、`AP→WM`）
| `recastMargin` | 切点 due 时刻与该歌「上次施放 + 120 秒」的差 | 正 = 复唱已就绪，负 = 抢在复唱前（会触发 `NoteSkipped`，`BardScheduler.cs:402`）
| `dotSnapshot` | DoT 施加/刷新的快照倍率（`PlanStatusSlot.DotSnapshot`） | 每条 DoT 的存活时间按**原始倍率**直方图（1.00 / 1.01 / 1.10 / 1.15 / 1.22 / 1.32 …，两位小数、ε=0.005 归并），不并区间——药水 1.10 与支援 1.15 必须分开
| `ppStacks` | 大地神的层数（PP 会清空全部诗心，取施放前一帧） | 每次 PP 的层数分布；不做「溢出层数」（世界量谱的上限截断不在本读数里）
| `coda` | `PlanCoda`/`radiant-finale` 的层数 | 每次终章的 Coda 数与 Encore 档位（`BardPotencyScalings.cs:102-111`）；无策略状态时 `rf*` 输出 `n/a`，`enc*` 仍读世界 `3863`
| `buffOverlap` | 猛者/BV/RF/药的状态区间 | 与团辅窗 `[5s,25) + 120k` 的交叠秒数
| `lockPerAction` | 动画锁事件的 `(actionId, peak, spanMs)` | 逐动作动画锁；今天整场只有 6 条 `WORLD lock`
| `weaveDenied` | 容量门拒绝的帧 | `BardResolver.cs:424-429` 的 `RemainingWeaveCapacity<=0` 或本 cycle 已 2 发
| `noteSkipped` | 搁置次数：歌侧按**段**记（第一次被判非法 → 真的切出去或歌换了），爆发侧按逐次记 | 按歌/爆发单步分组；两侧口径不同是有意的——歌侧重试间隔只有 `SongCutRetryMs`，按次记会被重试刷爆 |
| `obsGapMs` / `skippedFrames` | 观测层自身的空档 | >1000ms 的求值间隔与 `TryCopyStatuses` 失败导致的跳过时长/帧数

实现位置：`acr/src/AEAssist4.JobPack.Bard/BardProbeTracker.cs` 已有诗人段（`gauge`/`songProc`/`muse`/`link`，token 唯一定义在 `BardProbeLines.cs:14-18`）；新增读数优先走 summary 的聚合字段，不扩 `WORLD` 行骨架（包内约定：行骨架不自己发明）。聚合在 `tools/AEAssist4.BardAI.Trainer` 的 trace/eval 侧算，不改世界。

验收：同一 episode 跑两次逐位一致；`--skill-speed=2500` 下现有 summary 字段逐位不变（回归）。

## 3 世界输入族

| 输入 | 现状 | 改法 |
|---|---|---|
| `--skill-speed` | 世界 GCD 常量 2500（`SimulatedActionTiming.cs:15`）；`GcdMsForSkillSpeed(1162)=2415` 已有（`:28-35`） | trace/eval 加参数，默认 2500；三档 1000/1162/1300 |
| 逐动作锁 | `DefaultAnimationLockMs=600f`（`SimulatedActionTiming.cs:23`），`BardActionTable.cs:42` 全动作同值，药水 1500（`:57`） | 做成锁档位数据表 `BardLockProfile`（`default` 与今天逐位一致；`stress` 按动作族 500/600/700），trainer 用 `--lock-profile` 选档。真机日志只有 6 条 `WORLD lock`（peak 586–592ms），**不支持**按动作反推实测值，所以先做档位、不做逐动作标定 |
| `gcdJitterMs` | 无 | `--gcd-jitter-ms`，每格在基准复唱上加 `0..N` 的确定性扰动（`Episode/GcdJitterStream.cs`，FNV-1a → SplitMix64，无墙钟）；只在显式 >0 时生效 |
| 起手状态族 | 空量谱 | `--soul=0|65|100`、`--rep=0|3`、`--codas=1|2|3`、`--potion=on|off`；注入走世界 `SetGauge(JobGaugePayload(...))` |
| 长度族 | `free` 钉死 150 秒（`Episode/EpisodeScenarios.cs`） | 显式 `--episode-ms` 对 `free` 生效（不传仍 150 秒）；`RespectScheduleDuration` 已有 |
| 目标寿命族 | 只有死亡/恢复路径用 `TargetLifeEstimator` | 作为场景族注入（提前消失、切换目标） |

注意：`episode.PerturbSeed` 只由 `run --seed` 构造（`acr/tools/AEAssist4.BardAI.Trainer/Commands/EpisodeEvaluation.cs:70-78`、`EpisodeSuite.cs:50-54`）；本变更要求 trace/eval 也能显式装 jitter 与 phase 扰动，但不能让 `Selection` 五场的默认值变化（跨代尺子，`EpisodeScenarios.cs`）。

**已落地形态（M1）**：`--skill-speed` / `--gcd-jitter-ms` / `--lock-profile` / `--soul` / `--rep` / `--codas` / `--potion` 由 `Commands/CliOptions.cs` 解析，经 `TrainingWorld.Create(... skillSpeed, lockProfile)` 与 `EpisodeOptions` 下发；锁档位在 `acr/src/AEAssist4.JobPack.Bard/BardLockProfile.cs`（`BardJobWorld.ActionsForLockProfile` 是唯一入口，不引 DI、不动 `WORLD` 行）。

**M1 附带结论（原列为「1.38 档来源不明」）**：`dotSnapshot` 的 1.38 是乘积，不是隐藏常量——`1.15`（猛者强击，`BardActionTable.cs:401`）× `1.04`（光明神两尾声，`:402` 的 `PerStackBonus: 0.02f`）× `1.15`（队伍支援窗，`SimulatedPartySpec.cs:77-86`）= `1.3754`，按 `Math.Round(multiplier*100, AwayFromZero)`（`Observability/DotSnapshotHistogram.cs:30`）取整到 138。同套算式解释 1.20 / 1.22 / 1.34 / 1.40 / 1.54。**结论：不是「世界侧有未进模型表的增伤」，快照确实同时锁进自身增伤与队伍支援。**

## 4 基因组

基因 = 一组**可序列化的策略数据**，取值域由 `BardJobFacts`/`Facts.g.cs` 推出，不读人工攻略。产物与 `SchedulePlan`（`Policy/SchedulePlan.cs:41-63`）同族：默认轴 `WM cut 2000 / MB 2000 / AP 9500`、`Raging@0`、`BV@1`、`RF@1`、`Barrage@2`、`ApexHold(16496,8000,12000)`。

| 基因 | 取值域 | 依据 |
|---|---|---|
| `songAxis` | 6 种排列 × 每首切点 × 织入槽偏好（1/2/3）× 复唱未就绪时「等/搁置」 | 歌 45 秒、复唱 120 秒（`BardGaugeFacts.cs`）、Muse −4%/层 |
| `burstAxis` | 猛者/BV/RF/Barrage 的 `GcdOffset` 与排列、`ApexHold` | 倍率：猛者 1.15/20 秒、RF 1+2%×Coda、药 1.10/30 秒 |
| `dotPolicy` | 窗头 / 窗尾 / 任意 × 提前量 × 最小剩余 | 快照锁 45 秒（`BardDamageModifiers.cs:96-114`） |
| `ppPolicy` | 持到几层 × 诗心来源 × 溢出余量 | 档位 100/220/360（`BardPotencyScalings.cs:93-99`） |
| `weavePolicy` | 每 GCD 上限 × 槽偏好 × 歌切让位 | `MaxWeavesPerCycle=2`（`BardResolver.cs:424-429`） |
| `openerPolicy` | 前 8–10 个 GCD 的序列 | 由搜索生成，替代手写 `3g100`；首个 GCD 的 DotDelta 仍由算账决定 |

基因组不新增搜索身份以外的语义：每个基因最终只落到「排班项取值的组合」或「gate 的条件」，不落到新的 `if` 分支（`policy-values.md` 的形态约束）。

## 5 发现器：rollout → regret → gene → 蒸馏

### 5.1 rollout 扩到 oGCD

现有 `PriorityRolloutPolicy`（`Analysis/PriorityRolloutPolicy.cs:21`）用当帧投影状态、对每个 GCD 候选走 8 个 GCD 的前向，取模型期望伤害最大；oGCD 退回宿主贪心，结果只被 `PriorityModelExperiment`（`:9-16`）用。改法：

1. 在同一 rollout 里按 weave 槽 1/2/3 展开 oGCD（歌切、心碎、侧风、九天、终章），候选数按 `beam` 截断；
2. 世界只读（`TryUseAction` 由 `WorldExecutionHost` 走），计划回放用现有的计划执行器，不新增世界状态；
3. horizon 4–8、beam 32–128，计算时间计入在线评估。

### 5.2 regret ledger

每个决策点记 `regret = greedy.expected − rollout.best`，按 (决策类型, 相位桶) 聚合：

- 决策类型：歌切、爆发项、DoT 续期、PP、填充 GCD、weave 让位；
- 相位桶：歌内秒数、距窗头/窗尾秒数、GCD 剩余毫秒桶。

这是自动发现的主发动机：不需要人列问题清单，排行最高的 regret 会自动指向下一个基因。

### 5.3 gene miner

规则：某类 regret 在 ≥N 个 episode、≥M 个相位桶里稳定为正 → 翻译成一个基因条件 → 在 suite 上配对验证 → 成立进搜索，不成立写 `negative-results.md`（带配对读数与三集变化）。

### 5.4 蒸馏

rollout 的 8 步计划当教师，学生只能是「排班项 + 贪心 + gate」。目标写成学生在同一 episode 上的 regret ≤ ε；不写损失函数、不训练权重。ai-acr 早年删掉的「教师蒸馏」在这里以 rollout 为师重建，但**学生形态不变**——这是本变更与「引入神经网络」的界线。

## 6 目标函数与场景

```
objective = 加权 objective + worst-case + λ·方差惩罚
硬下限    dotUptime ≥ 阈值、songLapse == 0、noteSkipped ≤ 阈值
```

- 加权与 worst-case 都在 `Selection` 五场上算（跨代尺子不动）；`audit` 另设只读集。
- 硬下限默认 **advisory**：只打一行 `PASS/FAIL` 并点名未过场次，不改 `Score`、不改退出码；`eval --fail-on-floors` 才以退出码 1 阻断。`dotUptime` 排除 `DotBlocked` 场次（那种场次按定义没 DoT），读数里标出有效场次。
- 场景新增 `phase` 族：GCD 2415/2500、团辅窗 ±2 秒、DoT 相位 ±1 秒；`startState` 族、`length` 族、`targetLife` 族。
- `phase` 族里**只有 GCD 与 DoT 两轴带适应度压力**：目标函数是原始威力（`EpisodeResult.cs:185`），团辅窗只乘进世界伤害（`SimulatedCombatWorld.Party.cs:94-107`），策略侧相位又只按 `elapsedMs` 算（`BardObservation.cs:703-711`），所以团辅窗平移只改 `expected`/`buffOverlap`/`dotSnapshot` 与 `damage`，不动 `objective`。这轴降级为诊断，报告须显式标注。
- 死亡场景族用 `lossVsTwin`（见 [death-recovery-reanchor](../2026-11-22-death-recovery-reanchor/proposal.md)），不用绝对 potency。

## 7 实测读数（本变更的依据）

实战木桩（`Log-2026112120.log`，175.17 秒、无时间轴、solo、无药）与 `trace --schedule=free --opener=none`（150 秒）：

| 每 120 秒折算 | 实战 | 模拟 |
|---|---|---|
| GCD | 52.1 | 50.4 |
| oGCD | 49.3 | 46.4 |
| Pitch Perfect | 15.8 | 10.4 |
| Heartbreak | 15.1 | 15.2 |
| Iron Jaws | 2.7 | 3.2 |
| 绝峰箭 | 2.7 | 1.6 |
| 歌段（秒） | 43.25 / 43.50 / 33.94 / 45.0 | 42.70 / 42.50 / 39.30 |
| 第二圈猛者（秒） | 123.5 | 125.7 |

歌轴分岔的机制：`WM 43 + MB 43 + AP 34 = 120` = 歌复唱周期 → 切点余量 0–0.7 秒（`BardScheduler.TryDueSong`）；实战 AP→WM 晚 0.69 秒 → WM2→MB 差 0.36 秒 → 5 秒搁置（`BardScheduler.NoteSkipped` 的歌分支）→ 1.49 秒无歌、MB 晚 4.3 秒；模拟 AP→WM 差 1.6 秒 → 5 秒搁置 → AP 39.3 秒、第二圈 +4.5 秒。**这一条已修**：歌分支的搁置改由 `SongCutRetryMs = 1000` 决定（爆发项仍用 `BurstStepSkipGraceMs`），`2026-11-22` 起生产 trace `songLapse=0ms/0`、selection `floors` 由 `FAIL(songLapse:lindwurm)` 转 `PASS`。六档实测在 [policy-values.md](../../../../docs/ai-acr/policy-values.md)：`0` 档 phase 的搁置段数涨到 5（越过 `NoteSkippedSongFloor = 2`）被否证，`2500` 掉档，`5000` 留 `songLapse`，默认取 `1000`。

## 8 生产化

| 产物 | 落点 | 验收 |
|---|---|---|
| 切歌余量 | `BardPolicyParameters.SongCutRetryMs`（歌分支的搁置改由它决定，默认 `1000`），爆发项仍用 `BurstStepSkipGraceMs` | 生产 trace `songLapse == 0`（已达成：两档 GCD 都是 `0ms/0`）；`recastMargin` 允许为负（`−1600ms@AP>WM` 是构造性的，负余量与断档已解耦，读数改按 `songLapse` 判，见 [policy-values.md](../../../../docs/ai-acr/policy-values.md)） |
| 猛者偏移 | `SchedulePlan` 的 `BurstHead` 槽位（`4⁴ = 256` 点格点，`acr/config/search-space-burst-head.json`） | `2026-11-22` 三集配对复核否证（`reference-101` 中位 −0.066 %、`p = 0.82`；三集合计 +0.112 %、`p = 0.016` 但采纳会新增 `FAIL(noteSkipped:lindwurm)`），默认保持 `0/1/1/2`，见 [negative-results.md](../../../../docs/ai-acr/negative-results.md)「窗头槽位格点」 |
| 窗尾 IJ | `SchedulePlan` 新排班项（锚点 = 窗尾 − 1 GCD），由 `BardPruneRules` 在窗头未交齐前扣住 | `dotSnapshot` 里 **1.40** 桶覆盖 ≥ 1 次/窗（窗尾刷出的是「猛者 × 队伍支援 × 尾声」乘积，1.15 桶一分没涨，判据按 1.40 桶）。`2026-11-22` 否证：两轴六格读数退化到同一点（selection −30.74、phase −30.00、配对合计中位 0/p = 0.66），默认保持 `null`，见 [negative-results.md](../../../../docs/ai-acr/negative-results.md) |
| PP 持层 | 新 gate（3 层必交；2 层按 §3 的检测条件） | `ppStacks` 的层数分布上移且不退化、PP 每发层数分布上移。`2026-11-22` 否证：`ppStacks` 上移成立（`1:9 2:4 3:1` → `1:6 2:1 3:3`），但 selection 五格全负（−41…−63）且 `reference-101` 配对中位 −0.038 %，两个默认值都留 `0`，见 [negative-results.md](../../../../docs/ai-acr/negative-results.md) |
| 被否方向 | `negative-results.md` | 每条带配对读数 |

## 9 与现有契约/门禁的关系

- Fidelity 的 `UNTESTED`（量谱 / Coda / 诗心 / 药水，`docs/contracts/brd-fidelity-v1.md:43,142`）仍是缺口；本变更不假装补上认证，只把读数做成可对账的形态（`gaugeupdate` 的 `sourceID=null` 使归属不可判，`:430`）。
- `evaluation.md` 的五个原则与门槛不变；本变更只加读数，不移动门槛。
- `search.md` 的坐标下降与「7 旋钮」不变；本变更是它的上一层（结构基因），不替换它。
- `autonomous-planning-acr` 的 E2 离线求解不变；本变更为它提供保真输入与 regret 信号。

## 10 风险

1. rollout 扩 oGCD 后计算时间可能超过在线预算 → 用 beam 截断，时间写入 trace summary；
2. 基因组合爆炸（歌轴 × 槽偏好 × 复唱策略）→ 先离散穷举小空间，再交给 CMA-ES；
3. 目标函数加 worst-case 会让选优偏向保守 → 硬下限只做门，权重固定，不参与搜索；
4. 读数自身不可信（`songProc` 有 123ms 双记录）→ 先把探针写成「单帧一次判定」的可对账形态，再把读数当证据。





