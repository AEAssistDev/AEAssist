# 2026-11-04 训练闭环重建计划：先证明链路被消费，再谈训练

> 状态（2026-11-05 订正）：**P0、P1、P2.1–P2.3 已执行，记录见 §二之二至§二之四**；P2 退出条件未满足。后续训练方案改由 [2026-11-05 在线回报训练方案](2026-11-05-bard-on-policy-training-plan.md) 接管（本文 §二 的教师标签路线降为对照工具）。
> 稳定性判据的现行口径：`eval stability` 三项并列打印 `spread` / `repeat` / `signal`；实测 `repeat` 恒为 0（搜索确定性），故裁决用 `spread/signal`（`StabilityCommand.cs:314`）。§二之四 中"判据只能建在 repeat 上"是第一版推论，已被该实测取代。
> 提出日期：2026-11-04
> 触发来源：外部评审建议（P0–P3 四段），本文逐条核对后重排
> 前序计划：[诗人战斗算法攻坚与工程解耦计划](2026-11-04-bard-algorithmic-and-structural-roadmap.md)（Phase 2/3 已完成并提交，Phase 1 进行中）

---

## 零、为什么要另起一份计划

外部评审的核心判断是：**"目前项目推进慢，先别继续随机调网络或扩大训练量，先拿 20–50 个真实关键决策点，把'同一个状态下为什么选 A 而不选 B'逐笔算清楚。"** 这个方向我同意，理由不是它更新，而是它和我这两天的实测结论指向同一处——Phase 1 期间所有"调参"实验的读数都不动（见 §一 的三条负数结果），说明**我调的那条链路没有被端到端消费**。

但我逐条核对后发现，评审建议里有两处与仓库现状不符，必须先纠正再据此排期，否则会把工期花在已经做完的事情上：

| 评审说法 | 实测 | 处置 |
|---|---|---|
| "修复或禁用无效的 `--scenarios`" | **成立，且比评审说的更彻底**：`Program.cs:663` 解析、`:864-866` 建出 `seeds[]`，但 `seeds` **创建后从未被读取**——`LabelByRolling`（`:1777-1784`）的签名里根本没有种子参数，`:924` 的调用点也没传。`:1182` 的 `if (scenarios > 0)` 只决定是否打印 `rollouts=` 行，而 `PlanRollingTeacher.cs:236` 恒写 `RolloutCount = 1` ⇒ 那一行永远打 `rollouts=<样本数>`。`PlanTeacher.LabelAllScenarios` 存在但**只有 `teacher-labels` 命令（`:203`）走 `LabelAll` 非场景版**，`train-model` 一次都没调它 | 提为 **P1.0（最高优先）**：先修或物理删掉这个参数 |
| "旧 ES 默认配置约 349 场/代" | 默认 `Population = 24`（`CliOptions.cs:16`），每候选跑 `EpisodeScenarios.Training` 的 **11 场**（`EpisodeScenarios.cs:141-165`）⇒ 单代 **264** 场；另有每代一次的 `Selection()` **5 场** + 默认 ruler `0:40` 的 **40** 个 seed × 2 份权重 = **80** 场 ⇒ 合计约 **349 场/代**（264+5+80），与评审的 349 吻合 | 评审此处正确，P3 保留原判 |

---

## 一、已确认的硬事实（本轮实测，不是转述）

### 1.1 生产端从不读训练权重

```
grep -rn "BardTuning.Prior" --include=*.cs src/
  src/AEAssist.ACR.BardAI/BardAiRotationEntry.cs:117:            Tuning = BardTuning.Prior,
  src/AEAssist.ACR.BardAI/Ai/Runtime/BardPolicy.cs:94:  ?? (options.Weights is null ? BardTuning.Prior : ...)
  ...
grep -rn "weights.json|LoadWeights|GenomeLoader" --include=*.cs src/
  （零命中）
```

`BardAiRotationEntry.CreatePolicy`（生产装配的**唯一**入口）里 `Tuning = BardTuning.Prior` 是**写死的**。`src/` 下没有任何代码读取训练产出的权重文件，也没有任何从设置项注入权重的路径。**训练器能产出的 10 维基因组，生产端一次都没用过。**

这直接改变了 P0 的写法：P0 不是"验证训练出来的东西有没有被用到"，而是**它现在确实没被用到，先决定要不要接、怎么接**。

### 1.2 价值模型同样没进生产

`src/AEAssist.ACR.BardAI/Resources/plan-model.bundle.json` 实测 `certification: 0`（= `Development`，不是 `Certified`），因此：

```csharp
// BardAiPackageEntry.CreateRotation
return new BardAiRotationEntry().Create(_control, _host,
    BardModelBundleResource.IsUsableForProduction(model) ? model : null);
```

`IsUsableForProduction` 要求 `Certification == Certified` ⇒ 传进去的是 `null` ⇒ `BardValueEstimator` 三档里第二档（离线模型）**在生产上恒不命中**，实际走的永远是第三档 `HorizonScore + BuffCarryValue`。

这与 `certify-model` 的实测一致：`verdict=WorseThanBaseline (nothing written)`，`artifacts/planner/cert/` 至今不存在。**认证门是对的，不该绕过**（用户 m00948 决策 2 已明确"维持门不过就留空"）。

### 1.3 缺少"模型命中 / 越界回退 / 闭式兜底"的计数

```csharp
// BardValueEstimator.EstimateReturnToGo
var terminal = _kernel.EstimateReturnToGo(state, horizonMs);
if (!float.IsNaN(terminal)) return terminal;          // 档一：内核终止值
if (TryModelledValue(in state, horizonMs, out var m)) // 档二：离线模型
    return m;
... return passive + BuffCarryValue(...);             // 档三：闭式兜底
```

三档**互斥**、代码里写得清楚，但**没有任何计数器记录哪一档真正命中**。`grep -rn "Modelled" src/` 只有这三处，全是实现、无读数。⇒ 评审 P0 第 2 条（"分别记录模型命中、越界回退、闭式兜底的次数"）是**真缺口**，且是本计划第一优先要补的东西。

### 1.4 训练侧与生产侧的口径差异（0.5 秒的真实代价）

| 环节 | 值 | 出处 |
|---|---|---|
| 生产特征/搜索视界 | **37 500 ms**（15 格） | `PlanFeatures.cs:194` `LookAheadMs`；`BardPlannerBridge.cs:94` `EventHorizonMs` |
| 训练标签的终点 | **60 000 ms** | `tools/AEAssist4.Planner.Cli/Program.cs:140` `new BardPlanningKernel(60_000)`、`:664` `fightLengthMs = 60_000` |
| 训练标签的段长 | **1 000 ms**（默认） | `Program.cs:671` `segmentHorizonMs = 1_000` |

评审说的"60 秒标签、37.5 秒特征"**成立**，差别是 22 500 ms 而非 22.5 秒的一半。这一段在 P1 要正面对账。

### 1.5 Phase 1 期间三条"读数不动"的负数结果

这三条是"链路没被消费"的直接观测证据：

1. `BardTuning.DotRefreshRatio` 五档扫描（1.216 / 1.4 / 1.7 / 2.2 / 3.5），端到端读数**逐位相同**（`regression=23`，`dot-clip caustic=90.856237`）。原因：`trace` 的 4 096 条决策里 **4 096 条 GCD 分都是 `NaN`**，即每个 GCD 都来自规划方案（first-intent），束搜索的 `ImmediateDamage/LeafScore` 在这条路径上零投票权。
2. `BuffCarryValue` 归零、逐槽乘团辅、幅度扫 0.25–8 五组实验：没有一档把 `regression` 降到 23 以下，幅度轴**非单调**。
3. 节点预算 250 → 20 000（**80 倍**）：同一起点的开关位置**逐位不变**，只有分数从 9 625.899 变 9 670.899。

⇒ 在这些"调了等于没调"的现象被解释之前，继续调参或扩数据都是浪费。

### 1.6 `--scenarios` 是死参数（评审命中，比原说法更彻底）

```csharp
// tools/AEAssist4.Planner.Cli/Program.cs:863-866
var seeds = new ulong[scenarios];
for (var index = 0; index < scenarios; index++)
    seeds[index] = (ulong)(index + 1);
```

`seeds` 创建后**从未被读取**。`LabelByRolling`（`:1777-1784`）签名是
`(kernel, states, fightLengthMs, limits, candidateBuffer, destination, segmentHorizonMs)`——没有种子参数，`:924` 的调用点也没传。

后果链：
- `PlanRollingTeacher.cs:236` 恒写 `RolloutCount = 1` ⇒ `label.RolloutCount > 0` 恒真 ⇒ `rolloutTotal` 恒等于样本数；
- `:1182` 的 `if (scenarios > 0)` 只控制**是否打印** `train-model: rollouts=...` 这一行，不改变任何标签；
- `PlanTeacher.LabelAllScenarios` / `PlanScenarioEnsemble` 在 `src/` 里是完整实现，但 `train-model` 一次都没调过它们（`grep -rn "LabelAllScenarios" tools/` 只命中 `Program.cs:1771` 的一行注释）；
- `Program.cs:1771-1775` 的文档注释自己写着"场景枚举是'同一道题掷 N 次骰子'，滚动是'把一道长题切成 N 段'……所以这里用 `--segments` 明确二选一"——**说明作者知道这两条路不同，但把"二选一"实现成了"永远选滚动、`--scenarios` 静默失效"**。

最恶劣的一点不是功能缺失，而是**它会打印一行看起来正常的 `rollouts=` 读数**，让"我枚举了世界线"这件事有假证据。

---

## 二、计划（重排后的 P0–P3）

评审的四段方向保留，但**顺序与内容按 §一 的事实重排**。每一阶段的退出条件都可机械判定。

### P0 先证明链路被消费（最高优先）

**目标**：回答"我改的这一项，生产到底读不读"。

| # | 工作 | 判据 |
|---|---|---|
| P0.1 | 给 `BardValueEstimator` 三档加计数器（`TerminalHits` / `ModelledHits` / `ModelOutOfBounds` / `ClosedFormHits`），经 `BardPlannerBridge` 暴露成只读读数 | 一次 `--ai-run` 后四项之和 == 估值调用次数 |
| P0.2 | 在固定小型确定性场景（单 boss、无 proc 随机、60 秒）上对 10 维逐维做**大幅扰动**（每维 ×0.5 与 ×2.0），记录动作序列签名与 ledger 收益 | 每一维都产出"改前/改后"两行读数；序列签名相同则标注 `inert` |
| P0.3 | 把 P0.2 的结果落成一张表：**该维在生产路径上有无消费者** | 每一维都能给出"生产消费了没有"的结论，且与 §1.1 的静态检查一致 |
| P0.4 | 明确区分三份产物：开发模型（embedded，`certification=0`）、已认证模型（`artifacts/planner/cert/`，当前为空）、生产当前模型（现在 = 无，走闭式兜底） | 路线图与 `docs/ai-acr/open-gaps.md` 里三者的描述不再混用 |

**退出条件**：每次实验都能回答"改的是哪一条链路、生产实际消费了没有"。**任一条读不出消费关系，就不许进 P1。**

**已知会命中的结论**（可以先写进文档）：`DotRefreshRatio` 与 `DotRefreshWindowMs` 两维在生产路径上是 `inert`（无消费者），前者已有五档扫描证据、后者在 `BardTuning.cs` 注释里自己写着"X4，无决策侧消费者"。

### P1 修实验装置，再相信实验数字

| # | 工作 | 判据 |
|---|---|---|
| P1.0 | **修或删 `--scenarios`**：当前是纯死参数（`seeds[]` 建而不读，`LabelByRolling` 不接种子）。二选一：① 把种子接进滚动教师，真正枚举世界线；② 物理删掉 `--scenarios` 与 `seeds[]`，让 CLI 帮助不再声称它有效 | 选了 ①：`N=0` 与 `N=4` 产出不同 `RolloutCount` 与不同标签值；选了 ②：`grep -rn "scenarios" tools/AEAssist4.Planner.Cli/` 只剩 `--segments` 那条 |
| P1.1 | 测试断言真实 rollout 次数与使用的种子，而不只是比产物 hash | 新测试断言 `label.RolloutCount == N` 且换种子改变标签 |
| P1.2 | 标签时间跨度与生产对齐：把 `fightLengthMs`（当前 60 000）与 `LookAheadMs`（37 500）的差**显式登记**，并为 37 500 口径跑一组对照标签 | 两组标签在同一验证集上的误差差值与解释写进文档 |
| P1.3 | 教师收益拆项：`direct` / `dot` / `party` 三段分别记账（当前 `BardRewardModel` 里 `DirectRewardOf` 与 `PassiveValueOver` 已分开，但 `party` 折进 `ProductAt`，没有独立读数） | 三段之和 == 总收益，且能指出哪一段被双算 |
| P1.4 | 固定状态下逐项对账：**标签值 → 特征行 → 线上估值 → 最终分数** | 四个数在同一行上可并列打印，差异逐项可解释 |

**退出条件**：同一个固定状态的标签、特征、线上估值和最终分数，可以逐项对账。

### P2 少量高质量决策样本（20–50 个），不堆大数据集

针对三类关键局面：**DoT 续期 / 爆发窗开关 / proc 消耗**。

| # | 工作 | 判据 |
|---|---|---|
| P2.1 | 从同一个父状态分别执行**全部合法候选动作**，后续用相同环境、相同随机条件续跑 | 每个候选一行：`action / 教师值 / 模型值 / 实际续跑收益` |
| P2.2 | 输出"模型选 A、但 B 高多少、差在哪笔收益" | 差额能拆到 `direct/dot/party` 三段之一 |
| P2.3 | 用不同教师段长（1 000 / 2 500 / 5 000）与预算交叉验证同一批样本 | 排序稳定率可报；不稳定就说明样本本身赢家不唯一 |

**退出条件**：能明确指出模型错在哪里，而不是只得到一个更高或更低的总体 loss。

### P3 只有前面稳定后，才谈训练耗时与模型结构

评审的 349 场/代已核对成立（§零）。但**在 P0 证明链路被消费之前，优化并行度没有意义**。

保留为待办，不排期：ES 并行度、模型结构（层数/宽度）、`train-model` 的分段拼接成本。

---

## 二之二、P0 执行结果（2026-11-04 实测，已完成）

### P0.1 三档命中计数器（已提交 `93386d5`）

`BardValueEstimator` 新增 `Calls` / `TerminalHits` / `ModelledHits` / `ClosedFormHits` / `ModelRejectedHits`，
经 `BardPlannerBridge` 暴露成 `ValueCalls` / `ValueModelledHits` / ... / `ValueTiersSumToCalls`，
与 `Reset()` 的其他读数同步清零。回归 `ValueTiersAreMutuallyExclusiveAndCountable` 钉两条：
三档之和 == 调用次数；**没有接模型时 `ModelledHits` 恒为 0、`ClosedFormHits` 吃掉全部调用**——
后者就是生产今天的实情（§1.2 的静态结论，现在有了运行时读数）。

### P0.2 / P0.3 十维扰动：**全部 10 维在生产路径上都是 `inert`**

实验：`trace --weights=<扰动基因组> --schedule=m1s --episode-ms=540000`，
每维 ×0.5 与 ×2.0 各一轮，共 20 轮 + 1 轮基线。产物 `artifacts/tmp/p02/`，脚本 `artifacts/tmp/sweep-tuning.sh`。

| 读数 | 值 |
|---|---|
| objective | **118 807**（21 轮逐位相同） |
| 动作序列签名（提交轨迹 md5 前 12 位） | **`ea3e7bb133d2`**（21 轮逐位相同） |
| 提交动作条数 | **408**（21 轮相同） |

权重**确实被加载了**：故意给一个 2 维 `w` 数组会被明确拒绝
（`'bad.json' contains a 2-element 'w' array; expected 10 (current genome). Unsupported lengths are rejected, not decoded.`），
所以"扰动无效"不是文件没读到。

**原因（静态已闭合）**：`BardTuning` 十维的运行时消费者全部在**束搜索链**
（`BardSequenceValuation` / `BardWindowPlanner` / `BardRollout` / `BardOgcdOptions`），
而束搜索的入口 `BardDecisionLoop.EnsureSequenceDecision` **全仓零外部调用者**；
生产决策链是 `BardResolver` → `BardPlannerBridge` → `PlanDeadlineSearch`，
`grep -rn "BardTuning|tuning\." ` 在 `BardPlannerBridge.cs` 与 `BardPlanningKernel.cs` 里**零命中**。

⇒ **P0 的退出条件达成了**：这条链路的消费关系现在有读数（P0.2 的 21 行相同签名）与静态证据（调用图）两侧互相印证，
不再是"改了没反应"的猜测。

**由此得到一个必须正面的结论**：10 维基因组里**没有任何一维**能影响今天的生产决策。
在这件事被改动之前，`train-model` 训练出来的东西即使接进生产也不会改变任何一发动作——
这与 §1.1（生产写死 `BardTuning.Prior`）是两个独立的阻塞点，两个都成立。

| `BardTuning` 维 | 运行时消费者 | 生产可达 |
|---|---|---|
| `PartyBuffWeight` | `BardDamageModel.PartyBuffFactor` / `BardSequenceValuation` | 否 |
| `DotRefreshWindowMs` | `BardValuation.DotRefreshWindowMs`（doc 已自述"无决策侧消费者，X4"） | 否 |
| `DotRefreshRatio` | `BardSequenceValuation.ShouldRefreshDot` | 否 |
| `ApexHoldForWindowMs` | `BardSequenceValuation.ApexArrowDue` | 否 |
| `PitchPerfectSlackMs` | `BardSequenceValuation` 收尾余量 | 否 |
| `WindowGateLeadMs` | `BardWindowPlanner.Allows` | 否 |
| `WindowDeadZone` | `BardWindowPlanner.ChooseWindowStart` | 否 |
| `SoulVoiceOverflowPrice` | `BardRollout` 量谱结算 | 否 |
| `RepertoireOverflowPrice` | `BardRollout` 量谱结算 | 否 |
| `OgcdSetBranches` | `BardOgcdOptions` 分支截断 | 否 |

**下一步（P1 之前必须做）**：二选一——① 把束搜索重新接成生产决策者（等于回退 W2 的删除项，与"单一 owner"冲突）；
② 承认束搜索是**离线蒸馏专用**，把那 10 维从"可训基因组"降级为"离线近似参数"，
生产侧的决策质量改由规划器自身的估值与搜索承担。**我按 ② 推进**（理由：W2 删掉回退是刻意的架构选择，
`BardResolver.cs:530-547` 的注释逐字记录了"第二决策者"的三种害处）。

---

## 二之三、P1 执行结果（2026-11-04 实测，P1.0–P1.4 全部完成）

### P1.3 收益拆成 direct / dot / party 三段

新增 `PlanRewardSplit`（`src/AEAssist.ACR.Shared/Planning/PlanRewardSplit.cs`）与
`BardRewardModel.TransitionRewardSplit`，内核侧出口是 `RewardSplitOfTransition`。

**为什么必须先拆**：拆之前队伍支援的 +15% 折在 `BardDamageModifiers.ProductAt` 的返回值里，
与猛者强击、光明神、歌叠成一个数。于是"队伍那一份贡献了多少"没有任何读数——
问这个问题只能靠手算，而手算过的两次结论都不同。

**三段的口径**（写进类型 doc，不是口头约定）：

| 段 | 覆盖什么 | 已知偏差 |
|---|---|---|
| `Direct` | 自身直伤，**已扣掉队伍份** | 无 |
| `Dot` | DoT 跳伤，按施加那一刻锁住的快照倍率算 | **含队伍份**（快照里队伍与自身已相乘，事后无法还原） |
| `Party` | 自身直伤里的队伍支援那一份 | 只覆盖直伤，不含 DoT 快照里的队伍份 |

所以 `Party` 系统性偏低，但它是**可算**的。想把它补全，必须让 `PlanDotSnapshot`
额外记一个"队伍倍率"字段——那是改存储布局，不在 P1.3 范围内，登记为后续项。

**验收**（三条测试，`BardRewardTests` 13/13 通过）：
1. `TransitionRewardSplitAlwaysSumsToTheTotal` — 六种形态逐格断言三段之和 == 总收益。
2. `TransitionRewardSplitIsolatesThePartyWindow` — 窗外 `Party == 0`；窗内 `Direct == 280×1.02`、
   `Party == 280×1.02×0.15`，并断言 `Direct + Party` 等于带支援的总数（证明队伍份是**剥出来**的、
   不是另外加了一遍）。
3. `TransitionRewardSplitReconcilesEachSegmentAgainstItsOwnSource` — 逐段钉住来源，
   防止"胡乱摊派但总和相等"的实现蒙混过关。

**踩到的一个坑（值得记）**：第一版写 `if (action.IsWait) return new PlanRewardSplit(0f, 0f, 0f);`
提前返回，把等待期间的 DoT 累积丢了——等待不是"什么都没发生"，它照样跳 DoT。
测试立刻报 `Expected: 69 / Actual: 0`。改成只在 `direct <= 0f` 时短路、`passive` 照算。

### P1.4 `eval reconcile`：四个数并排可比

`tools/AEAssist4.BardAI.Trainer/Commands/ReconcileCommand.cs`，在固定局面上打出
教师标签值 / 特征行摘要 / 线上估值 / 搜索最终分数，外加三段拆账与档位计数器。

**判据是"差异可解释"，不是"四个数相等"。** 相等反而是错的——它们回答四个不同问题：

| 读数 | 回答什么 | 冷起点实测 |
|---|---|---|
| `label` | 到**战斗终点**（60 s）的完整回报，教师只许 6 个非等待动作 | 1406.325 |
| `features` | 生产视界（37.5 s）下的特征行 | count=165 nonZero=11 |
| `estimate` | 截断补偿项（闭式兜底，无模型） | **0** |
| `search` | 搜索累计，含估值看不见的首步收益 | 7749.549 |

**两个夹具各跑一遍**：冷起点 + 战斗局面（唱歌 → 上 DoT → 推到 9 s）。
只跑冷起点会让"闭式估值恒为 0"这个已知缺陷看起来像命令的实现问题。

战斗局面实测：`label=1469.417`、`estimate=278.048`、`search=10261.91`、
`split direct=288.456 / dot=41.208 / party=43.268`，三段**全部非零**、和 == 总收益。

**两次把"跑通了"当成功的教训**（都写在命令的注释里）：
- 第一版拆账区间取一格 GCD（2 500 ms），DoT 每 3 000 ms 跳一次 ⇒ `dot` 恒为 0，命令却退 0。
  改成 6 000 ms（跨至少一个跳点），并**加断言**：战斗局面下 `dot`、`party` 必须 > 0，否则退 1。
- 第一版用 `AdvanceToNextEvent` 推三次"下一个事件"，粒度由事件决定 ⇒ 一次可能跨过歌的
  45 秒到期、把刚上的 DoT 一起送走。改成 `AdvanceTo` 钉死到 9 000 ms。
- 第一版查 DoT 用的是 `IndexOfSelfStatus`，但 DoT 挂在**敌人槽位**（`PlanEnemySlot.Statuses`）
  ⇒ 恒为 -1，夹具一步都过不去。

**这个命令现在的价值**：`estimate=0` 不再需要重新推一遍"是不是坏了"（命令自己打 note）；
"标签比搜索小 5 倍"不再需要重新查一遍（`maxActions=6` 就印在那一行上）；
三段拆账是否对得上，是命令的**退出码**，不再靠人想起来去比。

### P1.2 标签跨度对齐：60 000 与 37 500 的对照

**登记**（把 §1.4 的分歧变成一次实测，而不是一句"有差异"）：

| 口径 | `--fight-length` | 出处 |
|---|---|---|
| 生产特征/搜索视界 | **37 500 ms** | `src/AEAssist.ACR.Shared/Planning/PlanFeatures.cs:194` `LookAheadMs`；`src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs:94` `EventHorizonMs` |
| 训练标签终点（默认） | **60 000 ms** | `tools/AEAssist4.Planner.Cli/Program.cs` 的 `fightLengthMs` |

**对照实验**（同一份课程、同一份采样，只改终点）：

```
dotnet Output/Tools/Planner.Cli/AEAssist4.Planner.Cli.dll train-model --fight-length 37500 --out artifacts/tmp/p12-short
dotnet Output/Tools/Planner.Cli/AEAssist4.Planner.Cli.dll train-model --fight-length 60000 --out artifacts/tmp/p12-long
```

| 读数 | 37 500（= 生产口径） | 60 000（= 现状） |
|---|---|---|
| `examples` / `truncated` | 72 / **72** | 72 / **72** |
| `ranking`（成对排序一致率） | **0.7406**（237/320） | 0.5265（169/321） |
| `rankingSibling`（同父候选） | **0.5714**（36/63） | 0.5312（34/64） |
| `mlpOverBlind` | **0.001846** | 0.0006643 |
| 验证集 loss | 157 996 | **103 723** |
| `targetScale` | 189.648 | 181.491 |

**三条结论**：

1. **两个口径下 `truncated` 都等于 `examples`（72/72）**。没有一条标签是完整回报——
   滚动教师在默认段长（1 000 ms）下从来没走到战斗终点。这比"两个终点差 22.5 秒"更严重：
   差别不在终点取多远，而在**根本没有一条标签看到了终点**。
2. **缩短到生产口径反而让排序变好**（0.5265 → 0.7406），代价是验证集 MSE 变大
   （103 723 → 157 996）。这不是矛盾：MSE 被 `targetScale` 放大，
   而排序一致率才是规划器实际用到的那个性质（它要选动作，不要预测绝对回报）。
   ⇒ **标签跨度和生产视界对齐是有收益的**，但收益体现在排序上，不体现在 MSE 上。
   拿 MSE 当选择依据会选错——这一点必须写在文档里，否则下一次又会拿 103 723 当"更好"。
3. **`--fight-length` 不是"标签跨度"这一个旋钮**：它也改 `PlanStateSampler` 的游走边界
   （`states[index].CombatEndMs`），于是两组实验的**样本本身**就不同。
   两个口径的差异因此不能全部归给"终点取多远"，还有"采到的状态分布不同"这一份。
   要单独量后者，得先固定样本、只改终点——那是另一件事，登记为后续项。

**产物**：`artifacts/tmp/p12-short`、`artifacts/tmp/p12-long`（都是 `PlanModelBundle` JSON，
`certification=Development`、`source=dev-uncertified`、`dirtySnapshot=true`）。

---

## 二之四、P2 执行结果（2026-11-04 实测，P2.1/P2.2 已落地）

### 新增命令 `eval siblings`

`tools/AEAssist4.BardAI.Trainer/Commands/SiblingsCommand.cs`，与 `eval reconcile` 共用
`Commands/BardFixture.cs`（同一个夹具：冷起点 + 交战局面，后者在 9 000 ms 处挂着 caustic-bite）。

从**同一个父状态**出发，把每一条合法候选各自当首动作，然后**在同一条世界线上**
（`ScenarioRandomSource(seed)`，与 oracle 共享）续跑到 60 秒视界，逐行打印：

```
action / teacher / model / rollout / regret / oracle / replaygap | direct dot party
```

`rollout` 与 `teacher` 都是**沿路径逐段累加** `BardPlanningKernel.RewardSplitOfTransition` 得到的三段拆账，
末端把 `HorizonScore`（全是已挂 DoT 的剩余跳）记进 `dot`。`replaygap` 是"重放总数 − oracle 自报总数"，
实测恒 `0`，证明拆账走的是搜索走过的那条路。

### 决定性发现：**oracle 在 60 秒视界上无法证明最优**

这是 P2 最重要的结果，它推翻了"拿教师当真值"这个前提：

| 视界 | 动作上限 | 节点预算 | expanded | `BudgetReached` | `OptimalityProven` |
|---|---|---|---|---|---|
| 60 000 | 8 | 150 000 | 150 009 | **是** | **否** |
| 15 000 | 8 | 400 000 | 400 007 | **是** | **否** |
| 15 000 | 4 | 400 000 | 400 004 | **是** | **否** |
| 15 000 | 3 | 400 000 | 400 004 | **是** | **否** |
| 15 000 | 2 | 400 000 | 15 164 | 否 | **否**（`ActionCapPrunes=128 296`） |

即使把动作数压到 2、预算抬到 40 万，`CapReached` 仍为真——动作上限剪掉 12.8 万条分支。
**这个问题的真最优在这台机器上算不出来**；oracle 给出的永远只是一个被剪断的现职解。

因此第一版读数里 **24 行的 `regret` 全是负数**（"贪心续跑比最优还高"）。那不是策略赢，是教师没解完。

### 修正后的口径：参照改成**实测**

既然真最优不可得，参照就换成实测：把每条候选真的续跑一遍，以其中最强者为参照。
它是真最优的**下界**，且可复现，不依赖任何预算是否够。排序也改为按 `rollout` 降序。

**交战局面实测（seed=12345，60 秒视界）：**

```
best      rollout=raging-strikes teacher=stormbite model=stormbite
          agree=False agreeTeacher=True agreeRolloutTeacher=False
modelpick rollout=2159.386 reference=2435.839 shortfall=276.453
regret    measured reference raging-strikes beats model's stormbite by 276.453
          | direct 285.983 dot -52.428 party 42.898 unattributed -0
```

`unattributed = 0`：差额**全部**归到三段之一，没有剩下无法解释的部分。这就是 P2.2 要的成品读数。

**冷起点实测：**

```
best      rollout=caustic-bite teacher=stormbite model=stormbite
          agree=False agreeTeacher=True
modelpick rollout=2030.055 reference=2030.055 shortfall=0
regret    measured reference caustic-bite beats model's stormbite by 0
          | direct 0 dot 0 party 0 unattributed 0
```

冷起点上 `shortfall=0` 是**并列**（两条候选续跑收益逐位相同），不是"模型对了"。

### 已修的五处口径错位

1. `model` 列 26 行全等（问了父状态，对每个候选都是常数）→ 改问 `afterAction`，再加首步那一发。
2. `dot` 段恒 0（拆账窗口取了首步的 `effectiveAtMs`）→ 改为整条续跑逐段累加。
3. `rollout` ≈11 464 而 `teacher` ≈2 000（rollout 走了深度 90 的 `PlanDeadlineSearch`）→ 改成按生产口径自己逐步选，步数上限与教师同一额度。
4. `rollout` 高于 `teacher`（两边不在同一条世界线）→ 统一用 `ScenarioRandomSource`。
5. **拆账重放崩 `ConsumeCharge`**（重放走求积档，oracle 走过的那条世界线上有的 proc 这里没有）→ 把 `source` 传进重放。

### 新增命令行选项

`--horizon`（续跑视界）、`--oracle-budget`、`--oracle-actions`、`--oracle-waits`。
它们存在的唯一理由是让"oracle 到底证没证明最优"可以被扫出来而不是靠改代码去试，
并且每次运行都把 `OptimalityProven` / `CapReached` / 各路剪枝计数印出来。

### P2.3 排序稳定率（`eval stability`，已落地）

`tools/AEAssist4.BardAI.Trainer/Commands/StabilityCommand.cs`。做法：对同一批同父候选，
按 **3 个段长 × 2 个预算 = 6 个配置**各排一次序，数"有多少配置与基准配置选中同一条候选"。

三个段长不是"小中大"三档，它们各自对应诗人域里的一个真实节拍：**1 000** = 一格 GCD 的 40%、
**2 500** = 一格 GCD、**5 000** = 两个 DoT 跳间隔。两个预算取 150 000（P2.1 同口径）与 75 000；
不再往上加第三档，因为上一阶段已证明抬到 40 万仍然 `CapReached`。

**实测读数**（seed=12345，60 秒续跑视界，26 条候选，`truncated=False`）：

| 夹具 | 段长 / 预算 | 赢家 | 值 | `proven` |
|---|---|---|---|---|
| cold | 1000 / 150000 | raging-strikes | 13 105.71 | no |
| cold | 2500 / 150000 | battle-voice | 13 275.37 | no |
| cold | 5000 / 150000 | burst-shot | 12 586.53 | no |
| cold | 1000 / 75000 | raging-strikes | 13 105.71 | no |
| cold | 2500 / 75000 | battle-voice | 13 332.31 | no |
| cold | 5000 / 75000 | wanderers-minuet | 12 292.29 | no |
| **cold 稳定率** | | | **2/6 = 0.333** | |
| engaged | 1000 / 150000 | raging-strikes | 12 238.10 | no |
| engaged | 2500 / 150000 | raging-strikes | 12 361.07 | no |
| engaged | 5000 / 150000 | radiant-finale | 11 115.45 | no |
| engaged | 1000 / 75000 | raging-strikes | 12 238.10 | no |
| engaged | 2500 / 75000 | battle-voice | 12 512.01 | no |
| engaged | 5000 / 75000 | wait | 11 053.53 | no |
| **engaged 稳定率** | | | **3/6 = 0.5** | |

**六个配置没有一个 `proven`**，与 P2.1 的 oracle 结论一致（60 秒视界上证不了最优，
多段拼接更是结构上不会自证）。

### 稳定率低分两种原因，必须分开量

只看"换了几次人"会直接得出错误结论（"搜索随机"）。第一版把 6 个配置赢家值的极差印成
`noise` 并据此判弃用局面，得到 cold 5.39×、engaged 8.18×、dotExpiry **24.87×**。
加第三个夹具（DoT 快到期）本意是找"信号大过噪声"的局面，结果反而更差——
这个反直觉表明**判据本身定义错了**。

回头看 dotExpiry 的六行：6547.84 / 6723.95 / 7225.77 / 7352.38 / 7486.79。
`5000` 段长那两档（6547、6723）**系统性偏低**，其余四档聚在 7225–7487。
这是"5000 这个切法在这里就是更差"的特征，不是"测了两次不一样"。所以：

- **设定差异**（`spread`）= 6 个配置（不同切法）赢家值的极差。它回答
  "结论有多依赖你怎么切这个搜索"，**不是误差**。它大只说明答案不稳定。
- **测量误差**（`repeat`）= **固定配置、只换世界线**（种子 12 345/12 346/12 347），
  赢家值的极差。这才是"同一个问题问两次结果差多少"。

判据只能建在后者上。命令因此改为三条并列打印：`spread` / `repeat` / `signal`
（信号 = 基准配置第一名与第二名的差），并在 `error/signal > 1` 时打

> `verdict   the measurement error swallows the lead -- this fixture cannot grade a model`

**这条修正本身就是一次实验装置的事故记录**：把设定差异当测量误差，
会把一个可用局面误判成不可用——而"系统性偏低"和"随机抖动"在极差这一个数上
长得一模一样。分开量之后才看得见它们。

### 这条结论对 P2.1 的含义

在 `error/signal > 1` 的局面上，**P2.1 的 `regret` 读数是不可用的**。
它拿"实测续跑最强者"当参照，而那个"最强者"可能只是几次抖动里最高的那一次。
用这种参照去说"模型选错了 276 分"，量到的是抖动不是错。

因此 P2 的退出条件（"能明确指出模型错在哪里"）今天**没有满足**。
下一步就是去找一个 `error/signal <= 1` 的决策点。

### 下一步（P2 的退出条件还没满足）

计划的 P2 退出条件是"**能明确指出模型错在哪里**"。今天的情况是：
两个夹具都**没有**一个领先幅度超过测量误差的赢家，所以它们不能用来指出模型错在哪里。

要走通，只差一件具体的事：**找到一个赢家领先幅度 > 噪声的决策点**。
候选方向（按代价从低到高）：

1. **缩短续跑视界**。噪声主要来自"滚多段 × 每段都被剪断"。视界 60 秒要滚 12–60 段，
   视界压到 15 秒段数少一个量级，噪声应随之下降；代价是标签变短。
2. **换成"赢家本来就有明显优劣"的局面**。DoT 断档前最后一拍（刷新 vs 不刷新差一整个 DoT）、
   爆发窗内 vs 窗外的一发高威力 GCD——这些局面的真实差额远大于搜索抖动。
   现在的两个夹具是"冷起点"与"刚唱完歌"，都不是这类局面。
3. **把 6 个配置换成 6 条世界线**（固定段长、变 seed）。它量的是另一个方向的误差，
   能与段长噪声分开报告；若两者数量级不同，就能判断该压哪一头。

按计划"每阶段提交"的约定，P2.3 的**工具**（`eval stability`）与**读数**在此提交；
找那个"信号大过噪声"的局面属于下一步，不在本次提交里假称已完成。

---

## 三、与现行 Phase 1 的关系

现行路线图 Phase 1 的目标是消解 23 条只读 KPI `REGRESSION`。本计划**不改那四类指标的目标值**，只改"用什么手段"：

- **停止**继续在 `BuffCarryValue` / `DotRefreshRatio` / 视界格数 / 节点预算上做扫参——四条轴都已被证明对读数无效或方向错误（§1.5）。
- **转向**先做 P0，把"哪条链路被消费"钉住；再按 P1/P2 去修真正被消费的那一段。
- Phase 1 里**唯一保留的进行中改动**是 `BardValueEstimator.FillPotency`（把窗内填充从常数 220 换成按该状态真实可打的 GCD 威力）。它把 `regression` 从 23 降到 **19**、`pass/30`、lindwurm 的 `own-buff-align-share` 从 0.608 升到 **1.0（PASS）**，是目前唯一被证实能移动读数的改动。是否保留由评审决定。

---

## 四、明确不做

1. **不通过修改认证标志强行上线模型**（用户 m00948 决策 2：门不过就留空）。
2. **不在 `src/` 里加权重加载通道**用来"先跑起来"——那会让"训练产物未进生产"这个事实被永久掩盖。
3. **不加回固定起手 / 旧决策路径**作为退路（`BardAiRotationEntry.cs:79-90` 已记明理由）。
4. **不为了读数好看去改 KPI 判据**（`BardKpiGate` 的三档判定与参考线不动）。

---

## 五、待评审确认的四个决策点

1. **P1.0 的 `--scenarios` 怎么处理**：① 把种子接进 `PlanRollingTeacher.LabelRolling`（真枚举世界线，但要处理"段 × 世界线 × 节点"三次预算相乘，`Program.cs:1771-1775` 明说开发冒烟阶段不值得）；② 物理删掉 `--scenarios` 与 `seeds[]`，只在帮助里保留 `--segments`。**我倾向 ②**：现在没有任何一份产物是场景枚举产出的，删掉它比修一条从没被用过的路更省，而且删掉后"这条读数不可信"就变成了编译期事实。
2. **P0.2 的扰动实验放哪一层**：`BardTuning` 十维是"收益参数"，生产写死 `Prior`；要验证"扰动会不会改动作序列"，得先有一条**能把权重塞进生产装配**的路径（现在没有）。是加一条仅供实验的注入点，还是只在训练器侧做扰动？
3. **§三 那条 `FillPotency` 改动是否保留**：它把 regression 从 23 降到 19、lindwurm 的 `own-buff-align-share` 从 0.608 升到 1.0，但改掉了"窗内按 220 填充"这个既有设计。
4. **P1.2 的对照标签要不要重训一次**：把 `fightLengthMs` 从 60 000 改成 37 500 会让已有 `artifacts/planner/dev/` 产物全部对不上，需要重跑 `train-model`。

---
