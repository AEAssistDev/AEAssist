# 自对弈策略搜索：任务

> 顺序 R1 → R2 → R3 → R4 → R5 → R6 → R7。R1/R2 与尺子选择无关，可以先做；R3 起依赖 G2 的严格度（design.md §8.1）。

## R1 联赛快照

- [x] 新增 `Search/LeagueSnapshot.cs`：`PolicyAssembly` 指纹、旋钮值、分副本 `ΔPotency` / `ΔDamageDealt`、KPI 摘要、`generatedOn`。
  - 落地：`LeagueSnapshot`（schema `self-play-league-v1`）+ `LeagueReading` + `LeagueKnob`；读数记的是**相对起点装配**的配对差（每个成员挂在同一原点，PFSP 算胜率不偏袒先入库者）；`DeltaDamageMedian` 先留 `null`，R3 填。
- [x] 新增 `Search/LeagueStore.cs`：`Append(snapshot)` / `LoadAll(directory)`，按指纹去重，坏文件报错不吞。
  - 落地：文件名 = `<指纹>.json`；同指纹同内容幂等、同指纹不同内容报错；`LoadAll` 目录不存在返回空表，坏 JSON 抛 `InvalidDataException` 带文件名。
- [x] `search run` 冠军换代时写 `artifacts/self-play/<tag>/league/<hash>.json`。
  - 落地：`search run --league=<dir> --tag=<name>`（缺省不写）；每次运行末把**最终冠军**相对起点在 fit/select 两集上的读数重算一遍再入册（不从 trial 里捡，trial 记的是单项改动），账目汇总多一个 `league` 段。
- [x] 测试：同输入两次写出的文件逐字节相同；重复追加同一快照不产生第二份。
  - `acr/test/AEAssist4.CombatRoutine.Fidelity/LeagueStoreTests.cs` 七条（幂等、往返、旋钮顺序、换装配成第二个成员、同指纹不同读数报错、坏文件报错、缺目录为空）。

**做完标志**：一次 `search run` 结束后联赛目录里恰好有一份冠军快照，内容与报告里的冠军指纹一致。
- 2026-11-20 冒烟：`search run --copies=2 --budget=2 --league=artifacts/self-play/smoke/league --tag=smoke` → 目录一份 `e1b58607…json`，`fingerprint` 与 `search done championHash` 一致；冠军未换代时读数为全 0（冠军 = 起点）。

## R2 PFSP 采样

- [x] 新增 `Search/PfspSampler.cs`：输入联赛快照与历史对阵矩阵，输出本轮的 k 个对手；权重 `w_i ∝ (1 - winRate_i)^2`，无放回。
  - 落地：`Weights`（归一化概率，缺项 = 0.5，全员满权重时退回均匀）、`Pick`（无放回，成员不足时全给）、`SeedFor`（FNV-1a over `tag:round`，不读时钟）；`SearchCommand.PfspOpponents = 3`。
- [x] 没有历史时按均匀权重。
- [x] 随机源由 tag 派生，不使用墙钟。
- [ ] 胜率来自 `matches.jsonl`——账本改由 R6 写（R3 已产出逐副本 `ReplicaDelta`，落盘与读回归 R6；现在调用方传空表，因此等价于均匀抽样）。
- [x] 测试：构造 3 个对手、胜率 1.0 / 0.5 / 0.0，抽样 500 次后最低胜率被选中的频率显著高于最高者；同一 tag 两次抽样序列相同。
  - `acr/test/AEAssist4.CombatRoutine.Fidelity/PfspSamplerTests.cs` 六条（权重偏向、全胜退回均匀、同种子同序列、无放回、频率排序、重复成员报错）。

**做完标志**：`--league=artifacts/self-play/<tag>` 时每轮打印选中的对手与权重，序列可复现。
- 2026-11-20 冒烟（联赛只有 1 个成员）：`search league path=league members=1` 后打印 `search pfsp round=1 opponent=e1b58607… weight=1`。

## R3 双尺子匹配

- [x] `PairedEvaluator` 的结果里补 `ΔDamageDealt`（现有 `SearchEval` 只带 `ΔRatio` / `ΔPotency`）。
  - 落地：`ScenarioReplicaReading.PolicyDamageDealt`（init 属性，取 `world.TotalDamageDealt`，含队伍窗乘区）→ `SearchEval.DamageDelta` + `Replicas`（逐副本 `ReplicaDelta`）。威力账与伤害账并列，`ObjectiveValue` 不动。
- [x] 新增 `Search/SelfPlayMatch.cs`：challenger 与指定对手在同批副本上配对，输出 G1（威力不劣）与 G2（窗伤害更好）两行判决。
  - 落地：`SelfPlayJudge.Decide/Evaluate`（baseline=对手、candidate=候选）、`GateVerdict`；`search match` 子命令接受装配快照或联赛成员，打印两道门 + 逐副本 `dRatio/dPotency/dDamage/sameDecision` + `verdict`（退出码 0/2）。G1 沿用 `ChampionLoop` 口径（中位 ≥ 0 且非「p ≤ 0.05 且 负向多于正向」），G2 是严格版「中位 > 0」。
- [x] 测试：构造三段人造数据（威力 +、伤害 −；威力持平、伤害 +；两者都 +），断言 G1/G2 的通过/拒绝符合 design.md §3。
  - `acr/test/AEAssist4.CombatRoutine.Fidelity/SelfPlayMatchTests.cs` 五条：威力弱必拒、威力涨伤害跌必拒（严格版核心用例）、威力平伤害涨接受、伤害全 0 不算更好、detail 带两个中位与指纹。

**做完标志**：一次候选对冠军的匹配打印两道门与逐副本明细，读数与 `eval scenario` 同源（都走 `PairedScenarioCommand.RunOne`，参考侧只用来钉住同一个世界）。
- 2026-11-20 冒烟 1（同一装配，copies=2）：`g1 pass … median=0` / `g2 fail damage: not more median=0` / `verdict reject`——G2 严格性端到端成立。
- 2026-11-20 冒烟 2（候选把绝峰箭 `ragingRemainingAtLeastMs` 8000→14000，copies=2）：`decisionChanges=2`、`g1 pass potency: not worse median=0`、`g2 fail damage: not more median=-36 pos=0 neg=2`、两行 `match replica … dDamage=-36 sameDecision=no`——决策变了、威力没变、伤害掉了 36，严格版拒；这正是「威力持平、窗伤害更差」的反例，说明双尺子确实分离出两个口径。
- 逐副本账进 `matches.jsonl` 归 R6；R3 只到终端表与 `SearchEval.Replicas`。

## R4 原则硬门

- [ ] 新增 `Search/PrincipleGate.cs`：读两侧 `BardKpiReport`，比 `resource-waste` / `dot-clip-per-min` / `wasted-burst-ms` / `control-violations`（不劣）与 `burst-covered-gcds` / `burst-window-actions`（不降）。
- [ ] 判决接入 `SelfPlayMatch`：G3 不过则拒，理由写进账。
- [ ] 测试：人为构造「威力 +0.2%、浪费 +1」的候选，必须被拒且 `reason` 指出是哪条 KPI。

**做完标志**：A4 的构造用例在测试里成立。

## R5 Critic 困难样本

- [ ] 新增 `Search/HardSetBuilder.cs`：从 `analyze deviation` 的 regret 与逐副本 Δ 排序取前 n 个困难点，写 `hard-set.json`（副本、种子、生成理由、当时读数）。
- [ ] `SelfPlayMatch` 增加 G4：hard set 上威力不劣。
- [ ] 测试：给定一份人造 regret 报告，产出的 hard set 覆盖最差点且可复现。

**做完标志**：一轮自对弈里 critic 至少产出一份 hard set，且下一轮候选在它上面被评估。

## R6 预算、报告与开关

- [ ] `search run --self-play=on|off`：off 时行为与现搜索逐位相同（A5）。
- [ ] `report.md`：联赛曲线（每代冠军的 R 与原则账）、接受项机制一句话、困难样本清单。
- [ ] 预算按「匹配次数」计，停止条件与 `ChampionLoop.Converged` 同义。

**做完标志**：`--self-play=off` 的三轴与接入前逐位相同；`on` 的报告可读。

## R7 验收

- [ ] A1 可复现：同 tag 两次 `on` 跑出相同联赛序列与账。
- [ ] A2 不劣：同一预算下自对弈冠军三集合计 ≥ 现搜索冠军，且无任一集成立地为负。
- [ ] A3 双尺子：至少一条「威力持平、窗伤害更好」的接受项，机制写进决策记录。
- [ ] A4 原则门：构造用例被拒。
- [ ] A5 无回归：`off` 三轴逐位相同。
- [ ] 同批更新 `acr/docs/ai-acr/search.md`（L2 一行与「下一步」表）、`negative-results.md`（若拒绝账里有可复用的负结果）。

**做完标志**：五条验收各有读数或测试，文档同批更新。
