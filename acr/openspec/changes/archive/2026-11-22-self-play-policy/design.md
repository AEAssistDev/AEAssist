# 自对弈策略搜索：设计

## 1. 现状（代码事实）

- `acr/tools/AEAssist4.BardAI.Trainer/Search/ChampionLoop.cs:67`：类注释写的是「冠军-挑战者循环：坐标下降 + 两道闸，自己和自己比」；接受判据是拟合集 `median ΔRatio > 0` 且精确双侧符号检验 `p ≤ 0.05`，确认集 `median ΔRatio ≥ 0` 且负向副本数不超过正向。
- `acr/config/search-space.json`：7 个旋钮（3 条歌轴 lead、1 个窗头 weave lead、1 个爆发步宽限、2 个绝峰箭窗口）。
- `acr/tools/AEAssist4.BardAI.Trainer/EpisodeResult.cs`：`TotalPotency`（直伤 + DoT，不含增伤/暴击）、`DamageDealt`（世界结算伤害，含队伍窗乘区）、`WindowExpectedDamage`、`WindowPotency` 都已在结果里。
- `acr/docs/ai-acr/negative-results.md` 的 G3.5：`--party=follow` 与默认逐位相同，因为支援窗只乘伤害、`fitness` 是原始威力。
- `acr/docs/ai-acr/search.md:122`：L2（副本专属离线求解）未做；L0 的组合复扫未做。

**缺口**：搜索的对手与上限都来自 FFLogs 参考集；原则里「吃爆发 / 对齐」在目标函数里不可见。

## 2. 对抗的形态

三层，全部在训练器侧：

```
候选 challenger
   ├── vs 联赛（历史冠军快照，PFSP 加权）
   ├── vs 冠军的困难样本（critic 挖出的 hard set）
   └── vs 原则账（浪费/爆发覆盖硬门）
```

- **联赛**：冠军每次换代写一份 `league/<hash>.json`（装配指纹、旋钮值、分副本 Δ、KPI 账）。快照只读，永不删除。
- **PFSP**：候选与联赛成员两两配对时，权重 `w_i ∝ (1 - winRate_i)^p`（`p = 2` 起步），抽样只取前 k 个「最打不过的」成员。这样候选不会靠欺负弱成员上位。
- **Critic**：每 N 轮跑一次 `analyze deviation`（regret）与逐副本 Δ 排序，取最差副本/最差决策点生成 hard set（副本 id + 种子 + 期望读数），下一轮候选必须在 hard set 上不劣。

## 3. 判决

一次匹配 = 同一批副本、同一批种子上 challenger 与对手各跑一次，逐副本配对：

| 门 | 判据 | 理由 |
|---|---|---|
| G1 威力不劣 | 配对 `median ΔPotency ≥ 0`，符号检验不支持「更差」 | 训练目标不换代 |
| G2 窗伤害更好 | 配对 `median ΔDamageDealt > 0` | 让「吃爆发 / 对齐」可观测；只对候选与**冠军**比，不对联赛成员比 |
| G3 原则账 | 四条浪费 KPI 不劣、两条爆发覆盖 KPI 不降 | 原则是裁判，不是事后审计 |
| G4 hard set | hard set 每个副本上 `ΔPotency ≥ 0`（逐点，不取中位） | 防止在困难样本上倒退 |

G3 的读数取自**同一次配对重放**（`ScenarioReplicaReading.Principle`），不是 `eval kpi` 的合成场景报告：后者的计时装配钉死在出厂值，给候选换排班时两侧会逐位相同，门就失效了。六条指标的名字与方向仍照 `brd-kpi-v1.md`：`control-violations` / `burst-window-actions` / `burst-covered-gcds` 直接复用重放读数，`resource-waste` 与 `wasted-burst-ms` 走宿主决策日志，`dot-clip-per-min` 走世界状态时间轴的 DoT 刷新事件。

G4 的 hard set 来自 `analyze deviation` 的 regret：每个决策点取最贵的、真正命中身份的偏离（`ForceApplied`、非 `ForceMissed`、无 error），只留超过报告噪声线的点，按 Δ 降序取前 8 个，写 `hard-set.json`。评估时只重放这些点所在的副本；**逐点硬门**而非中位——n 很小，允许一个已知难点退步就等于没有 critic。代价是它比 G1 严，可能挡掉只在少数副本上换时机的收益；R7 若证实挡得过头，先调规模与噪声线，不先松判据。

四条（没有 hard set 时三条）全过才接受。接受后冠军更新、快照入联赛；拒绝也写账（与 `SearchTrial` 同形），保证「这次接受是不是挑出来的」可复核。

**为什么 G2 是门而不是目标**：把 `ObjectiveValue` 换成伤害意味着所有历史读数、门槛、封存集作废。G2 只在「威力持平」时放行对齐收益，等价于 A4「两个世界都不劣」的推广；真要换目标函数是另一份变更。

## 4. 数据与产物

- `artifacts/self-play/<tag>/league/<hash>.json`：快照。
- `artifacts/self-play/<tag>/matches.jsonl`：逐场配对账（候选、对手、副本、ΔPotency、ΔDamage、KPI 差、判决）。
- `artifacts/self-play/<tag>/hard-set.json`：critic 产物（副本 + 种子 + 生成理由）。
- 报告 `artifacts/self-play/<tag>/report.md`：联赛曲线、接受项机制一句话、困难样本清单。

全部 gitignore；进树的只有代码与这份变更的文档。

## 5. 决策面

- v1：旋钮仍来自 `search-space.json`，但要求**每个策略参数都有旋钮与 KPI 消费者**；新增 `--space` 校验，出现没有消费者的旋钮即报错。
- v2（R5）：允许「决策点候选」——同一决策点的多个合法候选各带一个开关，用坐标下降逐个试；候选必须来自 `kernel.IsLegal` + 约束集，不允许手写优先级门。
- 代码级策略（例如 DoT 续期阈值族）不在 v1；它们要先把参数从常量提成 `BardPolicyParameters` 字段，再走同一套旋钮机制。

## 6. 与既有组件的关系

| 组件 | 复用方式 |
|---|---|
| `ChampionLoop` | 保留其两道闸与账目形状；新增联赛与 PFSP 采样，作为**对手选择器**插在前面 |
| `PairedEvaluator` / `AxisEvaluator` | 直接复用配对评估；只需额外回传 `DamageDealt` 与 KPI 行 |
| `RegretProposal` | critic 的输入：regret 报告 → hard set 候选 |
| `SearchSpace` | 扩为「旋钮 + 消费者校验」；v1 不改 JSON 形状 |
| `PrincipleReading`（同一次配对重放） | 原则账读六条同名同向指标；不新造指标语义 |

## 7. 预算与停止

- 每次匹配的评估次数与现搜索同量级（20 副本 × 2 侧）；一轮联赛匹配按 k=3 个对手算，预算约为现搜索的 3 倍。
- 停止：预算耗尽、或连续 2 轮无接受项（与 `ChampionLoop.Converged` 同义）。
- 可复现：随机源固定（种子由 tag 派生），不使用墙钟。

## 8. 开放问题

1. **G2 的严格度**：已定**严格版**（2026-11-20）：`median ΔDamageDealt > 0` 才接受。理由：宽松版等于放弃把「吃爆发 / 对齐」变成优化量；严格版挡掉的「威力 +、伤害 −」正是原则里说的"用对齐换威力"的反面。待观察的是拒绝账里这类项的频率——若频繁，再考虑按副本分级（例如只对窗内 GCD 占比高的副本严格）。
2. **联赛规模**：已定 k=3（`SearchCommand.PfspOpponents`）。依据是预算：一轮匹配的评估次数约为现搜索的 3 倍；k=5 留到"3 个对手已经打不穿"时再估。
3. **hard set 的来源**：已定**先做 regret 决策点**（2026-11-20，R5）：`analyze deviation` 已经逐点给出"这一格换掉值多少"，选点与理由都能落到单个决策；逐副本 Δ 最差适合做"再看一场"的事后核对，不适合当 G4 的构造输入（它只说某场差，不说差在哪一格，候选无从对齐）。若日后 regret 报告太贵，再补一条"按联赛成员的最低 Δ 副本直接组 hard set"的廉价路径。
4. **队友模型**：`SimulatedPartySpec.Default` 固定窗是假设，不是事实；G2 的读数依赖它。要不要同时跑「队友跟窗」与「固定窗」两个世界（A4 已用过这个形状）。

## 9. 不做什么

- 不做双人零和自博弈（没有第二个会适应的主体）。
- 不引入神经网络或梯度训练；搜索仍是坐标下降 + 淘汰赛。
- 不改生产包的执行面，不改 `ObjectiveValue`。
