# 诗人候选级先验计划（2026-11-05）

> 状态：**已落地并经配对读数采纳**（2026-11-05）。先验已嵌进包、在生产入口装载。
> 上一轮"在线回报残差"（状态级 V）在 [`2026-11-05-bard-on-policy-training-plan.md`](<2026-11-05-bard-on-policy-training-plan.md>)
> 的 P3 按止损条款放弃；这份计划是那条线的重新定向：**同一批标签，换模型要回答的问题**。

## 一、问题

生产决策链是 `BardResolver → BardPlannerBridge → PlanDeadlineSearch`（闭式估值 + 截止期搜索）。
它有两个已证实的性质：

1. **估值饱和**：搜索预算 250 → 20 000 节点，读数不变（`docs/plans/2026-11-05-bard-on-policy-training-plan.md` §2）。
   也就是说闭式估值对"哪条轨迹更值"分辨力有限，加预算没有用。
2. **状态级 V 加进候选比较 ≈ 常量**：P3 四轮 DAgger 全部 REJECT（最好 −12.03 %），
   因为标签（"这段整体值多少"）不描述搜索要回答的问题（"这几个候选挑哪个"）。

于是把问题换成**候选级排序**：同一个父局面下，给候选动作打分，直接回答"挑哪个"。

## 二、已完成

### 2.1 同父成对标签（`eval deviants --pairs`）

`tools/AEAssist4.BardAI.Trainer/Commands/DeviantsCommand.cs`：

- 每个决策点记录父局面的 165 维特征（`PlanFeatures.Write`）与**每个候选**的实测回报。
- 实测回报的口径：**强制这一发，然后交给生产搜索续跑到底**。
- `--search-continuation` 把续跑从 `PlanGreedyRollout.TryChoose`（单步贪心）换成
  `PlanDeadlineSearch.Run`（生产那一份，`ProductionLookAheadMs = 37_500` /
  `ProductionMaxDepth = 90` / `ProductionNodeBudget = 250`）。
- 这一步是**必须的**：贪心续跑从不唱歌、从不用纷乱箭/碎心箭，于是"强制这一发"把这些动作的
  全部价值算成收益，标签里最强的动作是歌与纷乱箭（假象）。换生产搜索后续跑后，
  闭式估值的 top-1 从 0.002 升到 0.211 —— **"闭式没有分辨力"有一半是续跑造出来的**。

读数（45 秒窗口，留出 seed 10016–10031，846 点 / 12 382 条候选行）：

| 打分器 | top-1 | 每点后悔值（威力） |
|---|---|---|
| 闭式估值（生产现状） | 0.211 | 543 |
| 无上下文的静态动作表 | 0.679 | 96.5 |
| 线性「动作 × 状态特征」岭回归 | **0.845** | **37.8** |

`engaged` 夹具上闭式 0.397 / 543 → 静态表 0.679 / 96.5 → 线性 0.679 / 65.1：
**缺的是动作级先验，不是更深的函数逼近**，所以模型刻意保持线性。

### 2.2 拟合（`eval fit-candidates`）

`tools/AEAssist4.BardAI.Trainer/Commands/FitCandidatesCommand.cs`：

- 逐局面 SGD，动作分块（每个动作一条 165 维权重 + 偏置），**组内标准化标签**
  `(measured − 组均值) / 组标准差`，240 轮，`lr = 0.08` 带 0.02 衰减，确定性洗牌，权重范数上限 40。
- 两个会静默退化的坑，均已修并写进注释：
  ① 不按组标准化标签 → 训练段 top-1 只有 0.215；② 不做归一化步长（NLMS）→ 0.217。
- 产物：`{featureCount, lookAheadMs, splitSeed, lambda, featureMean[165], featureStd[165], actions:[{key, bias, weights[165]}]}`。
- 读数：训练段 433 点 top-1 **0.857** / 后悔 33.9；留出 413 点 top-1 **0.845** / 后悔 **37.8**。

### 2.3 接线

- `src/AEAssist.ACR.Shared/Planning/Jobs/Bard/BardCandidatePrior.cs`：打分器
  `score = bias[key] + Σ w[key][i]·(f[i] − mean[i]) / std[i]`；产物形状不对返回 `null`（不抛，由调用方决定）。
- `src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs`：`ApplyCandidatePrior`
  在搜索给出方案之后给**当帧候选域**打分，首选与方案首步不同、领先超过
  `PriorOverrideMargin` 时**只替换首步**（其余步骤原样，分数保持搜索那一份）。
- `src/AEAssist.ACR.BardAI/BardCandidatePriorResource.cs` + `Resources/candidate-prior.json`：
  嵌入资源，生产入口 `BardAiPackageEntry.CreateRotation` 装载并传进 rotation。
  坏产物让装配失败，与值模型那一侧的判据一致（不降级）。

## 三、读数（同 seed 配对，`run --episode-ms=150000`，`artifacts/reports/p10/`）

基线 = 同一个二进制、不带 `--candidate-prior`。**门类对比只能这么测**（`eval e2e` 两臂同吃代码门）。

### 3.1 先验可以覆盖任意动作（否决）

| 余量 | mean | 95 % CI | 改善 |
|---|---|---|---|
| 0.15 | −16.76 % | [−19.88 %, −13.63 %] | 0/32 |
| 0.3 | −12.34 % | [−14.28 %, −10.37 %] | 0/32 |
| 0.6 | −0.73 % | [−1.57 %, +0.14 %] | 13/32 |
| 1.2 | −0.37 % | [−1.46 %, +0.70 %] | 15/32 |
| 2.5 | −0.25 % | [−0.43 %, −0.09 %] | 1/32 |

单调趋零而且从不为正：**让单步打分去改 GCD 顺序，就是在和搜索最强的那一半打架**。
（另有一个接线缺陷被这条读数照出来：方案首步没有参数时曾无条件允许覆盖，
导致爆破箭/绝峰箭那一格被随便一个动作顶掉；改成"先验没意见就不动"后才得到上表。）

### 3.2 只允许覆盖 oGCD（采纳）

| 余量 | mean | 95 % CI | 改善 |
|---|---|---|---|
| 0.3 | +0.801 % | [+0.146 %, +1.496 %] | 23/32 |
| **0.6** | **+0.947 %** | **[+0.346 %, +1.601 %]** | **21/32** |
| 1.2 | −0.133 % | [−1.325 %, +1.078 %] | 15/32 |

**留出 64 seed（10064–10127，未参与任何调参）**：+0.686 %，95 % CI [+0.201 %, +1.178 %]，
46/64 改善（min −3.87 %、p50 +0.89 %、max +6.23 %）。CI 下界为正 ⇒ 过采纳门。

生产链路：`--ai-run` 六阶段全过，`potency=21890`（之前 21550）、`gcd=50`、`dot=1780`。
`eval ratio` 不受影响（R=1.0699 / lower95=1.0477，与接线前逐位相同）——那条尺子走的是重放臂，
不经过 `BardAiPackageEntry.CreateRotation`，所以**不能**用它证明先验有效。
`eval kpi --suite=reference` 同理：三场的 `burst-window-actions` 仍是 17 / 22 / 23，
`resource-waste` 仍是 `0/1/2/12` 那一组，与接线前逐字节相同——它也不走生产入口。
**能看见这条改动的只有配对 `run` 与 `--ai-run`**，这一点必须写下来，否则下一次会有人拿
"KPI / ratio 读数没变"当成"先验没生效"。

## 四、决定

1. **先验只覆盖 oGCD**（`BardPlannerBridge.PriorOgcdOnly`）。GCD 的先后留给搜索。
2. **余量 0.6**（`PriorOverrideMargin`），单位是拟合时组内标准化的威力。
3. **进生产**：`BardCandidatePriorResource` 嵌入 + 生产入口装载。它与值模型的 certification
   是两套判据：值模型决定"能不能当生产估值来源"，先验决定"要不要改首步"，后者由配对读数裁定。
4. 训练器保留 `--candidate-prior=<json>` 开关，用来跑"装 vs 不装"的对照。

## 五、不做的事 / 已知缺口

- **不改 GCD 顺序**（读数见 §3.1）。要重开这条，先解决"单步打分 vs 整条轨迹"的同构问题。
- **不把它当估值用**：`CandidatePrior` 不进 `EstimateReturnToGo`、不进 `IsLegal`、不进搜索预算。
- 标签仍是 **45 秒窗口**；生产场次是 150 秒。窗口更长的标签没采（每点多一次完整搜索，成本线性涨）。
- `eval ratio` 覆盖不到这条改动，它的验收只能靠配对 `run` + `--ai-run`。
- 没有 certification 概念：产物换成另一份拟合时没有任何自动检查会拦住它。
  如果这条线要继续长大，第一件事是给产物加"训练集/留出集 top-1 与后悔值"的自描述字段，
  并让装配在读到时核对（形状对、数字在范围内）。

## 六、下一步（按性价比排序）

1. **把标签窗口拉到 150 秒**，重采一批（`eval deviants --pairs --horizon=150000` 已有开关），
   看 oGCD 读数还能不能涨——这是最便宜的一次真实增益。
2. **让先验只做 oGCD 集合内的排序**，而不是"覆盖 VS 搜索首步"：现在它赢过搜索才生效，
   而在 oGCD 集合内部它本来就更擅长（那一组里搜索的分差很小）。
3. 若 §五 的自描述字段加上，再把"合格与否"做成装配期的硬判据。
