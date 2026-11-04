# ACR AI 策略训练与运行时交接文档

## 1. 技术目标

### 1.1 主要交付目标

- **构建 100 级诗人 AI 策略，并在统一模拟环境中与 FFLogs Top20 参考轨迹比较。**项目计划要求分别运行参考轨迹和新 AI，输出统一口径的威力与五原则指标。  
  **原文**：“在同一个模拟环境中分别评估**参考轨迹**和**新 AI 策略**。”  
  **出处**：[诗人 Top20 交付计划：25–29](<docs/plans/2026-11-01-bard-top20-delivery-plan.md#L25-L29>)。

- **验收主张限定在模型内部。**逐副本比较 AI 与参考轨迹的等效威力，规定单侧 95% 下界达到 0.98 才代表模型内接近；这不是实机 DPS 或真实 FFLogs Top20 的证明。  
  **原文**：“每副本下界 ≥0.98 代表**模型内接近**。”  
  **出处**：[诗人 Top20 交付计划：42–48](<docs/plans/2026-11-01-bard-top20-delivery-plan.md#L42-L48>)。

- **训练目标是使离线训练、在线搜索与端到端评价口径一致。**现有实验反复出现离线排序改善但在线威力下降。  
  **原文**：“让训练优化的量、搜索用的量、上线考核的量三者同源。”  
  **出处**：[价值模型重做计划：7–26](<docs/plans/2026-11-03-bard-value-model-rework.md#L7-L26>)。

### 1.2 当前评价边界

- 参考侧是日志中实际观察到的行为，AI 侧是在同一环境中经不同随机种子运行的策略；两者不是同一 seed 下人类策略与 AI 策略的反事实对照。现有 60 份数据是开发集，独立测试集仍待补充。  
  **原文**：“这比较‘AI 对观测到的人类轨迹’，不是人类策略在同一 seed 下的反事实期望。”  
  **出处**：[诗人 Top20 交付计划：33–36、47](<docs/plans/2026-11-01-bard-top20-delivery-plan.md#L33-L47>)。

- 训练世界的队伍增益目前仍采用统一合成模板，不能当作逐份真实日志的队伍窗口。  
  **原文**：“现有训练世界仍是统一 `[5s,25s) ×1.15` 周期模板。”  
  **出处**：[诗人 Top20 交付计划：40](<docs/plans/2026-11-01-bard-top20-delivery-plan.md#L40>)。

## 2. 技术路线

### 2.1 运行时：观测、规划、执行

1. **入口与决策权。**诗人包注册 GCD、oGCD 两条策略 lane，不再注册固定 45 秒起手计划；当前生产决策链为 `BardResolver → BardPlannerBridge → PlanDeadlineSearch`。  
   **原文**：“这里没有 `.Plans(...)`，也没有 Always lane 的起手请求”；“生产决策链是 `BardResolver` → `BardPlannerBridge` → `PlanDeadlineSearch`。”  
   **出处**：[BardAiRotationEntry.cs：71–100](<src/AEAssist.ACR.BardAI/BardAiRotationEntry.cs#L71-L100>)；[训练闭环重建计划：185–189](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L185-L189>)。

2. **每帧状态准备。**Resolver 对同一时刻去重，刷新观测，将跨帧 DoT 快照写回，将用户控制等信息合并为规划约束，并在规划前对账先前动作提交。  
   **原文**：“同一个时刻只刷新一次”；“上一帧交出去的那一发，配上回执了吗”。  
   **出处**：[BardResolver.cs：668–705、772–782](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L668-L782>)。

3. **在线搜索。**当前搜索视界为 37.5 秒，最大深度为 90，节点预算为 250。实际调用使用 `PlanDeadline.Unbounded`；`ReplanBudgetMicros = 4000` 是记录的目标值，**不是当前执行的墙钟截止**。存在外部注入方案时，其优先于自算方案。  
   **原文**：“决定方案的是节点数，不是墙钟”；“`ReplanBudgetMicros` 降级成**只被记录、不被执行**的目标值”。  
   **出处**：[BardPlannerBridge.cs：142–172](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L142-L172>)、[BardPlannerBridge.cs：766–813](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L766-L813>)。

4. **首动作提交。**规划器输出的首动作经 token 和合法性硬门检查后才交给相应 lane；搜索未产出方案时不伪造动作。提交与实际执行回执分开记录。  
   **原文**：“预算内一条完整轨迹都没有：**不伪造方案**。”  
   **出处**：[BardPlannerBridge.cs：846–867](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L846-L867>)；[BardResolver.cs：893–962](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L893-L962>)。

### 2.2 运行时：价值估计与模型门

- **估值为三级顺序：**先取内核终止值；取不到时尝试离线模型；模型不可用时退回 `HorizonScore + BuffCarryValue`。闭式部分只计算可读到的收益，文档明确它是下界，不是完整未来价值。  
  **原文**：“它是**下界**，不是 `V`”；`return passive + BuffCarryValue(in state, horizonMs);`。  
  **出处**：[BardValueEstimator.cs：62–92](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardValueEstimator.cs#L62-L92>)。

- **模型先经过认证门。**包入口加载嵌入 bundle 并校验拓扑，但仅在 `IsUsableForProduction(model)` 成立时传给策略，否则传 `null`。当前嵌入 bundle 标记为 `certification: 0`，即 Development。  
  **原文**：`BardModelBundleResource.IsUsableForProduction(model) ? model : null`；“`certification: 0`（= `Development`，不是 `Certified`）”。  
  **出处**：[BardAiPackageEntry.cs：57–64](<src/AEAssist.ACR.BardAI/BardAiPackageEntry.cs#L57-L64>)；[训练闭环重建计划：40–52](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L40-L52>)。

- **生产参数装配与训练产物是两个独立问题。**生产入口写死 `Tuning = BardTuning.Prior`；另据调用图和扰动实验，这十维的消费者位于生产不可达的旧束搜索链。因此，仅把权重文件接入装配也不能证明动作会改变。  
  **原文**：`Tuning = BardTuning.Prior,`；“10 维基因组里**没有任何一维**能影响今天的生产决策。”  
  **出处**：[BardAiRotationEntry.cs：109–117](<src/AEAssist.ACR.BardAI/BardAiRotationEntry.cs#L109-L117>)；[训练闭环重建计划：170–209](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L170-L209>)。

### 2.3 离线训练与评价路线

- **教师标签：**从采样状态运行规划教师，使用声明的真实战斗终点和滚动分段搜索生成回报；段长控制每次搜索的范围，不应替代战斗终点。  
  **原文**：“终点始终是 `--fight-length` 给的那一个，滚动改变的只是‘每次搜索看多远’。”  
  **出处**：[Planner CLI：1720–1735](<tools/AEAssist4.Planner.Cli/Program.cs#L1720-L1735>)。

- **价值模型：**历史版本采用两层 ReLU MLP；最初 68 维输入、两个 64 单元隐藏层，共 8,641 个参数。后续实验扩充了状态身份、目标 DoT 信息和量谱特征，并约束标准化输入。  
  **原文**：“`64×68+64 + 64×64+64 + 64+1 = 8 641` 参数”；“特征行 68 → 101 列”。  
  **出处**：[价值模型重做计划：20–24](<docs/plans/2026-11-03-bard-value-model-rework.md#L20-L24>)、[价值模型重做计划：186–196](<docs/plans/2026-11-03-bard-value-model-rework.md#L186-L196>)。

- **训练与离线评价：**有 MSE 和 pairwise logistic 两条损失实验臂，另记录全样本对排序和同父候选组内排序。两种损失量纲不同，不能直接比较损失数值。  
  **原文**：“成对 logistic 损失是**无量纲的 nats**”；“搜索每帧只比‘同一个父状态下的兄弟候选’。”  
  **出处**：[负结果记录：4776–4829](<docs/ai-acr/negative-results.md#L4776-L4829>)；[价值模型重做计划：218–228](<docs/plans/2026-11-03-bard-value-model-rework.md#L218-L228>)。

- **端到端认证：**候选模型与闭式基线进行同口径运行对照；认证检查 bundle、报告和 reading 的身份及质量，未接受时不写认证产物。  
  **原文**：“非 `Accepted` 时打印 `certify-model: verdict={acceptance} (nothing written)` 并退 1。”  
  **出处**：[算法与结构路线图：141–150](<docs/plans/2026-11-04-bard-algorithmic-and-structural-roadmap.md#L141-L150>)。

## 3. 已完成工作

> 本节“完成”指源码或文档记录的对应工作已落地，不表示模型已达交付目标。本文未重新运行构建、测试或训练。

### 3.1 运行时及观测

- **规划器已成为生产选招路径。**固定起手不再注册；GCD、oGCD 两条 lane 使用同一策略，规划器在当帧观测和约束基础上生成方案。  
  **原文**：“现在的 owner 求的是整条轨迹（`PlanDeadlineSearch`）。”  
  **出处**：[BardAiRotationEntry.cs：75–100](<src/AEAssist.ACR.BardAI/BardAiRotationEntry.cs#L75-L100>)。

- **估值命中计数已添加。**记录总调用、终止值、模型值、闭式回退及模型拒绝次数；文档记录了三档互斥、三档之和等于调用次数的测试。  
  **原文**：“`TerminalHits + ModelledHits + ClosedFormHits == Calls` 恒成立。”  
  **出处**：[BardValueEstimator.cs：94–118](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardValueEstimator.cs#L94-L118>)；[训练闭环重建计划：160–168](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L160-L168>)。

- **训练奖励拆账已实现。**`PlanRewardSplit` 将收益分为 direct、dot、party；但 DoT 快照中的队伍增益目前仍计在 dot 中，party 因而不是完整队伍贡献。  
  **原文**：“`Dot`……**含队伍份**”；“`Party`……只覆盖直伤”。  
  **出处**：[训练闭环重建计划：218–238](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L218-L238>)。

### 3.2 教师、诊断与认证工具

- **教师终点口径已修正，并暴露真实截断。**历史实现曾把搜索视界写成战斗终点；改为声明的 `fightLengthMs` 并使用滚动教师后，报告开始区分截断与到达终局。  
  **原文**：“`HorizonReached` **结构上不可达**”；“终点改成由调用方声明的 `fightLengthMs`”。  
  **出处**：[负结果记录：4649–4677](<docs/ai-acr/negative-results.md#L4649-L4677>)。

- **无效的 `train-model --scenarios` 参数已删除。**旧实现创建的种子数组没有被标签路径消费，打印的 rollout 数不能证明多世界线训练。场景枚举能力仍存在于其他教师 API，但 `train-model` 不再声称使用它。  
  **原文**：“`--scenarios` 已于 2026-11-04 物理删除”；“`train-model` 不再声称自己在用它。”  
  **出处**：[Planner CLI：1730–1735](<tools/AEAssist4.Planner.Cli/Program.cs#L1730-L1735>)。

- **认证流水线已实现，但模型没有过门。**2026-11-04 文档记录候选 115,274.6，对闭式基线 121,399.9，判定 `WorseThanBaseline`；未写认证产物。  
  **原文**：“`verdict=WorseThanBaseline`……115,274.6 vs 闭式基线 121,399.9”。  
  **出处**：[算法与结构路线图：141–150](<docs/plans/2026-11-04-bard-algorithmic-and-structural-roadmap.md#L141-L150>)。

- **同父候选诊断已落地。**`eval siblings` 对同一父状态的候选进行后续比较；`eval stability` 比较不同段长和预算下的候选排序。两者当前读数的证明边界见第 4 节。  
  **原文**：“对同一批同父候选，按 **3 个段长 × 2 个预算 = 6 个配置**各排一次序。”  
  **出处**：[训练闭环重建计划：329–405](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L329-L405>)；[训练闭环重建计划：407–416](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L407-L416>)。

## 4. 遇到的问题与实验记录

### 4.1 当前训练产物尚未改变生产决策

| 项目 | 事实与证据 |
|---|---|
| 十维参数无生产决策效果 | 2026-11-04 对每维分别乘 0.5 和 2，加上基线共 21 轮，objective 都为 **118,807**，408 个动作的轨迹签名均为 `ea3e7bb133d2`。权重文件格式错误会被拒绝，因此不能简单归因于文件未读入。**原文**：“全部 10 维在生产路径上都是 `inert`。” **出处**：[训练闭环重建计划：170–196](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L170-L196>)。 |
| 价值模型未进生产 | 嵌入模型是 Development，认证门传入 `null`。**原文**：“传进去的是 `null`。” **出处**：[训练闭环重建计划：40–52](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L40-L52>)；[BardAiPackageEntry.cs：61–64](<src/AEAssist.ACR.BardAI/BardAiPackageEntry.cs#L61-L64>)。 |
| 调参读数不动 | `DotRefreshRatio` 五档扫描读数逐位相同；`BuffCarryValue` 扫描没有降低当时的 23 条 regression；节点预算 250→20,000 时开关位置不变。该 23 是当次只读 KPI 读数，不等同于 CI 失败数。**原文**：“端到端读数**逐位相同**。” **出处**：[训练闭环重建计划：77–83](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L77-L83>)；[算法与结构路线图：18–51](<docs/plans/2026-11-04-bard-algorithmic-and-structural-roadmap.md#L18-L51>)。 |

### 4.2 教师标签与评价基准不稳定

- **搜索成本和截断造成样本选择偏差。**历史教师修正后，4 秒段、50 万节点仍不能完整走完；1 秒段、50 万节点得到 86 个样本、77 个截断。高阶段到达终点的样本明显不足：非标准资源 8/32、干扰 8/32、义务 2/31。  
  **原文**：“高阶段的完整回报产不出来。”  
  **出处**：[负结果记录：4685–4708](<docs/ai-acr/negative-results.md#L4685-L4708>)。

- **37.5 秒与 60 秒对照不能单独证明视界长度的因果作用。**两组各有 72 个样本且全部截断，记录的排序一致率分别为 0.7406、0.5265；战斗终点改变也改变了采样分布。  
  **原文**及实验明细见：[训练闭环重建计划：284–322](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L284-L322>)。

- **同父续跑的“最强候选”尚不是已证明最优值。**记录中 60 秒/150,000 节点及另一组 15 秒/400,000 节点搜索均未证明最优；实际最强续跑只能作为已观察到的参照，不能把模型与它的差直接当成真实最优后悔值。  
  **原文**：“实测续跑最强者”。  
  **出处**：[训练闭环重建计划：329–405](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L329-L405>)。

- **候选胜者随搜索配置变化。**六种段长/预算配置中，cold 与基准胜者一致的有 2/6，engaged 有 3/6；六个配置均未证明最优。  
  **原文**：“**六个配置没有一个 `proven`**。”  
  **出处**：[训练闭环重建计划：407–435](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L407-L435>)。

- **稳定性判据的文档与工作区代码不一致。**计划区分不同配置间的 `spread` 与固定配置换 seed 的 `repeat`，称判据应基于后者；当前工作区未跟踪的命令代码则使用 `spreadRatio <= 1f`，注释记录三条世界线的 `repeat` 为零。这两处目前不能合并成同一结论。  
  **原文**：计划称“判据只能建在后者上”；代码写“**主判据用 `spread / signal`**”。  
  **出处**：[训练闭环重建计划：438–469](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L438-L469>)；[StabilityCommand.cs：300–330](<tools/AEAssist4.BardAI.Trainer/Commands/StabilityCommand.cs#L300-L330>)。

### 4.3 价值模型：离线指标与在线结果不一致

以下均为文档中记录的**历史实验**，不是本次重跑结果。

1. **增加样本和搜索深度未稳定改善在线表现。**一组实验中，样本 265→403，离线排序 0.8315→0.8788，但在线威力 85,905→14,960；采样深度 6→12 时，另一组在线威力 162,885→19,110。  
   **原文**：“离线……↑，在线……↓。”  
   **出处**：[价值模型重做计划：11–18](<docs/plans/2026-11-03-bard-value-model-rework.md#L11-L18>)。

2. **MSE 与 pairwise logistic 在该批样本上差异很小。**140 个样本、882 对中，MSE 排对 665 对，pairwise 排对 669 对；后者只多 4 对。曾有报告错误地把无量纲 logistic 损失乘上威力尺度平方。  
   **原文**：“0.7585 − 0.7540 = +0.0045，即 882 对里多排对 **4 对**。”  
   **出处**：[负结果记录：4776–4827](<docs/ai-acr/negative-results.md#L4776-L4827>)。

3. **历史模型将等待排在攻击之前。**一批五个 seed 的模型/基线总威力为 9,730/97,200，GCD 为 18/244；另一批五个 seed 模型总威力为 0。调查记录指出模型输出随剩余视界变化的方向使搜索奖励等待，而训练见过的视界不覆盖生产使用的 37.5 秒。  
   **原文**：“模型把‘继续打’估成‘继续等’”；“`head=0` 是 `PlanAction.WaitActionId`。”  
   **出处**：[负结果记录：4838–4916](<docs/ai-acr/negative-results.md#L4838-L4916>)。

4. **训练与生产输入分布不一致。**历史记录发现 MP、战斗终点已知性和剩余视界等特征口径不一致；调整后在线读数仍低于基线，没有因此通过认证。  
   **原文**及具体对照见：[负结果记录：4931–5015](<docs/ai-acr/negative-results.md#L4931-L5015>)。

5. **补特征一度改善离线、恶化在线；标准化截断后恢复一部分。**68→101 列后，离线验证和排序改善，但在线 gain 从约 96,397 降至 77,684；训练和推理统一把标准化值截到 ±4 后，gain 回到 108,266.7，仍低于该次基线。  
   **原文**：“补完特征之后**在线端反而崩**”；“夹 `z` 到 ±4”。  
   **出处**：[价值模型重做计划：186–198](<docs/plans/2026-11-03-bard-value-model-rework.md#L186-L198>)。

6. **缺失 DoT 身份导致不同状态在输入中无法区分。**补入目标身上两种 DoT 的身份后，记录的 `stormbite` 从 0→9 次，DoT 威力 1,000→3,730，gain 108,266.7→114,681.2；基线为 121,399.9。  
   **原文**：“模型没有任何依据决定补哪条。”  
   **出处**：[价值模型重做计划：200–214](<docs/plans/2026-11-03-bard-value-model-rework.md#L200-L214>)。

7. **全对排序不能代替同父候选排序。**starts 为 8/16/32 时，全对排序从 0.7058→0.8116→0.8582，组内排序却从 0.7203→0.6966→0.6692；在线 gain 分别为 103,145.1、115,274.6、112,831.1。同父损失臂在一组对照中也未改善组内排序，在线低于 MSE 臂。标签不稳定是文档中的未证假说，不是已确认根因。  
   **原文**及结果表见：[价值模型重做计划：218–267](<docs/plans/2026-11-03-bard-value-model-rework.md#L218-L267>)；[负结果记录：5685–5769](<docs/ai-acr/negative-results.md#L5685-L5769>)。

### 4.4 历史策略训练与奖励设计的失败尝试

| 尝试 | 结果、失败点及原文出处 |
|---|---|
| **388 维策略 ES / 蒸馏** | 最佳蒸馏版本相对基线 −1.7%；30 代 × 12 的 ES 探针 −2.7%；反事实标签 −3.4% 至 −41.6%。该路线及 388 维实现已删除。**原文**：“Learned / 388 维删除。” **出处**：[负结果记录：14–20](<docs/ai-acr/negative-results.md#L14-L20>)。 |
| **十维坐标搜索** | 64 个候选后训练族 +0.22%，但 Selection −0.1%，留出 `mix7` −0.9%，当时未采纳。该历史实验发生在旧决策路径；不能与当前十维不可达的结论混为同一次实验。**原文**：“训练族的 +0.22 % 落在 0.3 % 噪声线内。” **出处**：[负结果记录：111–122](<docs/ai-acr/negative-results.md#L111-L122>)。 |
| **线性终端价值 V** | 15 维岭回归价值接入后，Selection −3.01%，`lindwurm` DoT 覆盖 98.7%→90.6%；该臂已删除。**原文**：“整条臂已删除。” **出处**：[负结果记录：103–109](<docs/ai-acr/negative-results.md#L103-L109>)。 |
| **影子价格 D3** | 对配对扰动拟合的资源、DoT、窗口及 GCD 价格接入搜索后，Selection −0.73%，Heldout −1.98%；记录指出 DoT 重复计数和窗口口径错配等问题，相关 opt-in 后来删除。**原文**：“接进叶子的方式重复计数。” **出处**：[负结果记录：144–151](<docs/ai-acr/negative-results.md#L144-L151>)。 |
| **拟合状态 V 和逐动作 Q，D4** | 状态 V 的诱导策略合并 −6.912%，逐动作 Q 合并 −6.608%；虽然 Q 的整体 R² 约 0.97，动作差的 contrast R² 为负。相关实现后来删除。**原文**：“线性模型解释状态水平、解释不了动作差。” **出处**：[负结果记录：153–160](<docs/ai-acr/negative-results.md#L153-L160>)。 |
| **DoT 未来跳伤势函数** | 历史实验中 gain 升至 117,243.7，但 Iron Jaws 施放频繁且七项门禁为红；记录指出续期本身使势函数增加，产生刷新激励。该实验已撤回。**原文及读数**：[负结果记录：5396–5454](<docs/ai-acr/negative-results.md#L5396-L5454>)。 |
| **扣除旧 DoT 跳伤** | 历史实验 gain 为 112,893.4/123,540.6；复盘指出全局 tick 相位不因刷新重置，扣除本会发生的旧跳会形成重复计价。该实验已撤回。**原文及复盘**：[负结果记录：5455–5502](<docs/ai-acr/negative-results.md#L5455-L5502>)。 |
| **资源库存定价** | 历史实验中，闭式 gain 改善，但重训模型 gain 从 115,274.6 降至 86,540.8；记录指出 Apex 消耗与后续 Blast 解锁收益存在计价边界，直接叠加又可能重复计数。该实验已撤回。**原文及对照**：[负结果记录：5606–5669](<docs/ai-acr/negative-results.md#L5606-L5669>)。 |

### 4.5 运行时性能及历史机制问题

- **当前节点预算并不代表已满足帧耗时目标。**源码记录的历史 20,000 帧实验中，池化与 250 节点后每帧分配约 2.75 MB、p99 2.34 ms，仍高于计划中的 p99 1 ms；该数据不是本次复测结果。  
  **原文**：“p99 2.34 ms……1 ms / 2 ms 还差一截。”  
  **出处**：[BardPlannerBridge.cs：150–172](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L150-L172>)。

- **历史 250 ms 重算节流造成决策相位错配。**源码记录：节流时 `gcdFromPlan=0`，去掉后为 473；当前实现已去掉该节流。  
  **原文**：“方案的第一步取决于**这一刻**世界里哪些动作合法。”  
  **出处**：[BardPlannerBridge.cs：128–140](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L128-L140>)、[BardPlannerBridge.cs：832–840](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs#L832-L840>)。

## 5. 出处说明与时效

### 5.1 本文证据的优先顺序

- **当前代码与工作区文件：**用于描述装配、调用和实际判据，例如 [BardPlannerBridge.cs](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardPlannerBridge.cs>)、[BardValueEstimator.cs](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardValueEstimator.cs>) 和 [BardAiRotationEntry.cs](<src/AEAssist.ACR.BardAI/BardAiRotationEntry.cs>)。源码注释中的历史叙述仍须与实际调用区分。
- **现行计划的执行记录：**用于说明实验设计、读数和阶段状态，例如 [训练闭环重建计划](<docs/plans/2026-11-04-bard-training-loop-rebuild.md>)。
- **历史负结果：**用于记录特定版本和实验条件下的失败，不直接代表当前实现，例如 [负结果记录](<docs/ai-acr/negative-results.md>)。

### 5.2 已发现的文本冲突

- **训练闭环计划内部状态冲突：**首页写“待评审”“尚未开工”，后文又记录 P0 完成、P1.0–P1.4 完成及 P2 实验。本文将后文明确标日期的执行记录与当前源码分别列出，不将首页状态当作唯一现状。  
  **出处**：[训练闭环重建计划：1–6](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L1-L6>)；[训练闭环重建计划：160–168、218](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L160-L168>)。

- **运行时注释存在旧说法：**[BardResolver.cs：792–802](<src/AEAssist.ACR.BardAI/Ai/Runtime/BardResolver.cs#L792-L802>) 的注释称规划器“不参与选招”；而当前入口和较新的调用图记录表明 `PlanDeadlineSearch` 是生产选招路径。本文按实际装配及较新调用记录描述，不把该旧注释当现状。

- **旧调参文档与较新实测存在时效差：**关于十维参数的早期实验记录针对当时的旧束搜索路径；2026-11-04 的调用图与 21 轮扰动指出当前生产路径十维均不可达。  
  **出处**：[负结果记录：111–122](<docs/ai-acr/negative-results.md#L111-L122>)；[训练闭环重建计划：170–209](<docs/plans/2026-11-04-bard-training-loop-rebuild.md#L170-L209>)。

### 5.3 调查范围

- 本文基于当前工作区的只读文件调查；**未重新运行构建、测试、训练或认证**。文中性能与实验数值均为对应文件所记历史读数。
- 当前工作区包含未提交修改，且 [StabilityCommand.cs](<tools/AEAssist4.BardAI.Trainer/Commands/StabilityCommand.cs>) 为未跟踪文件；其行为应理解为**工作区现状**，不等同于已提交版本。
- 未能从本次调查独立确认的实机性能、独立测试集结果及当前模型认证通过结果：**待补充**。
