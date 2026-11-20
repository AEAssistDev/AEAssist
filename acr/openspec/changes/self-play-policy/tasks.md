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

- [x] 新增 `Search/PrincipleGate.cs`：读两侧原则账，比 `resource-waste` / `dot-clip-per-min` / `wasted-burst-ms` / `control-violations`（不劣）与 `burst-covered-gcds` / `burst-window-actions`（不降）。
  - 落地：`PrincipleReading`（六条指标，同向同名）+ `ScenarioPrinciples.Measure`（同一次配对重放里量，不采样、不额外跑世界）；`ScenarioReplicaReading.Principle` → `SearchEval.ChallengerPrinciples/OpponentPrinciples`（整批副本求和）→ `PrincipleGate.Judge`。
  - **口径修正（2026-11-20）**：原计划读两侧 `BardKpiReport`，但 `eval kpi` 只跑合成场景、计时装配钉死在出厂值（`BardEpisodeRunner` 没有接 `--plan`），给候选换排班时两侧报告会逐位相同，门形同虚设。改成读同一次重放的账：`control-violations` / `burst-window-actions` / `burst-covered-gcds` 直接取 `ScenarioReplicaReading` 的同名读数（同一份 monitor 与窗口回放）；`resource-waste` 走 `host.DecisionLog`（绝峰箭灵魂之声 < 80、完美音调诗心 < 2、纷乱箭 10 秒内没有辉煌/影噬/爆破）；`wasted-burst-ms` 走 `DecisionLog` 的爆发开关发数 × `FightSchedule.CoveredMs(Invulnerable, …)`；`dot-clip-per-min` 走 `world.StatusTimeline` 的 DoT 刷新事件（刷新前剩余，单位秒/分钟）。六条全部与 `brd-kpi-v1.md` 同向。
- [x] 判决接入 `SelfPlayMatch`：G3 不过则拒，理由写进账。
  - `SelfPlayMatch.Principles`；`Accepted => G1 && G2 && G3`；`search match` 打印 `match gate g3 pass|fail <六条读数与变差项>`。
- [x] 测试：人为构造「威力 +0.2%、浪费 +1」的候选，必须被拒且 `reason` 指出是哪条 KPI。
  - `SelfPlayMatchTests` 三条新增：浪费 +1 但威力/伤害都赢仍拒（detail 含 `resource-waste`）、`burst-covered-gcds` 变低拒、两侧相等过。

**做完标志**：A4 的构造用例在测试里成立。
- 2026-11-20 冒烟（candidate 把绝峰箭 hold 8000→14000，copies=2）：`g1 pass`、`g2 fail damage median=-36`、`g3 pass principles: not worse`、`verdict reject`；g3 行打印 `resourceWaste=68 dotClipPerMin=64.749 wastedBurstMs=0 controlViolations=0 burstCoveredGcds=8 burstWindowShortfall=35`（两侧相同，因为这次候选只挪绝峰箭时机，不动 DoT 与窗内计数）。
- 口径自检：`eval kpi` 的 `dot-clip-per-min` 在 free 场景是 28.68 s/min（8 次刷新 / 71 700 ms），与本口径同量级；重放里数值更大是因为 m2s 轴每个爆发窗强制重铺 DoT。
- 行为不变：R4 只加读，三轴重跑仍是 `median=1.0313 / 1.0875 / 1.0787`、`policyPotency=1 656 505 / 2 313 530 / 2 134 555`（与 R3 后逐位相同）；快速门全绿。

## R5 Critic 困难样本

- [x] 新增 `Search/HardSetBuilder.cs`：从 `analyze deviation` 的 regret 排序取前 n 个困难点，写 `hard-set.json`（副本、类别、车道序号、时刻、Δ、动作；带源报告路径与命令行）。
  - 只收 `ForceApplied` 且非 `ForceMissed`、无 error、Δ 超过报告噪声线的点——按目录兜底命中的 Δ 不算"这一格值多少"。
  - 排序确定：Δ 降序 → 集名 → rank → 车道 → 序号；同 tag 同报告重跑逐字相同。
  - `HardSetStore` 负责落盘/读取（schema `self-play-hard-set-v1`），`search hard-set --report=… --generated-on=… [--out=…] [--tag=…] [--max-points=…]` 是入口（只读报告、不重放，秒级）。
- [x] `SelfPlayMatch` 增加 G4：hard set 上**逐点**威力不劣（`ΔPolicyPotency ≥ 0`，逐点硬门而不是取中位——n ≤ 8，允许一个已知难点退步就等于没有 critic）。
  - `PairedEvaluator.EvaluateRanks` 只重放 hard set 涉及的 rank；缺任一 rank 直接失败，不许静默缩小 hard set。
  - `search match --hard-set=<path>` 打印 `match gate g4` 与逐点 `match hard …` 行；不给 hard set 时 G4 缺席，总判决不含它。
- [x] 测试：`HardSetTests` 6 条（只挑超噪声且真命中的点、顺序稳定且受 `maxPoints` 截断、快照往返、拒异种 schema、一点退步即拒、全不劣才过）。

**做完标志**：一轮自对弈里 critic 至少产出一份 hard set，且下一轮候选在它上面被评估。
- 2026-11-20 冒烟：
  - `search hard-set --report=artifacts/reports/analysis/m4-dev-after.json --max-points=4` → 4 点（`reference#1 song-switch/ogcd[0] dPct=1.8023` 最贵，其余 0.9676 / 0.6451 / 0.5632）。该报告是 `m4-deviation-v2`，命令会打一条口径提示（v3 才按 `PolicyWindowPotency` 读前缀威力），挑选只用排序，故照用。
  - `search match --challenger=…apex14 --opponent=<league member> --set=reference --copies=2 --hard-set=…` → `g1 pass`（主集 `dPotency=0`）、`g2 fail`、`g3 pass`、**`g4 fail hard-set: worse n=4 worst=-320 at=reference-101#1`**，逐点行显示 reference-101#1 的两个 ogcd 点各 −320、reference#1 两点为 0。这正是 critic 的意义：主集威力没动，但已知难点所在的另一集副本掉了 320。
- 口径备注：hard set 的"逐点不劣"比"整体中位不劣"严，天然会挡掉一部分只在少数副本上换时机的候选；若 R7 发现它把收益也一起挡掉，先调整 hard set 规模与噪声线，再考虑放宽到"最多一个点可小幅退步"。

## R6 预算、报告与开关

- [x] `search run --self-play=on|off`：off 时行为与现搜索逐位相同（A5）。
  - 落地：缺省 `off`，新增代码全部包在 `if (request.SelfPlay)` 里；`on` 在 `ChampionLoop` 之后跑一轮 `SelfPlayRound.Run`（PFSP 抽对手 → 逐场 `SelfPlayJudge`），**全部场次接受**才提升，否则回退到起点（`outcome with { Champion = start }`）。`on` 需要 `--league=<dir>`（对手即成员），缺了直接报错。
- [x] `report.md`：联赛曲线（每代冠军的 R 与原则账）、接受项机制一句话、困难样本清单。
  - 落地：`SelfPlayReport.Write` 五段——起点/候选/判决、联赛表（逐成员逐集的 ΔR / ΔPotency / ΔDamage）、这一代接受项（`knob=value` + fit/select 中位）、逐场四门表、困难样本（hard set 与逐点 ΔPotency）。同输入两次写出逐字相同；路径统一正斜杠。
- [x] 预算按「匹配次数」计，停止条件与 `ChampionLoop.Converged` 同义。
  - 落地：`--self-play-matches=<n>`（缺省 `PfspOpponents`=3）决定这一轮最多打几场，场数即自对弈预算；搜索循环自己的 trial 预算 `--budget` 不变。理由是两级预算单位不同（trial 是坐标下降的评估次数，match 是配对判决），换算成同一口径只能靠估，反而失真。停止条件仍是 loop 的 `Converged`；自对弈只在循环结束后跑一轮，不参与坐标下降。

**做完标志**：`--self-play=off` 的三轴与接入前逐位相同；`on` 的报告可读。
- 2026-11-20 冒烟（`--self-play=on --self-play-matches=1`，联赛只有起点一个成员）：`promoted=no`、`g1 pass g2 fail g3 pass g4 -`、`verdict reject`，账本两行（两轮）`round=1/2`，报告五段齐全。
- 账本细节：`matches.jsonl` 一行一场，含四门结果与 detail、`accepted`、`decisionChanges`；PFSP 胜率 = 成员赢（候选被拒）的比例。
- 联赛幂等口径：冠军指纹已经是成员时 `search run` 跳过入库（只打印现有文件名）。同一指纹的读数会随尺子版本演进（R3 加了 `ΔDamage` 中位），若仍按"同指纹不同内容报错"处理，正常重跑会被卡死；`LeagueStore.Append` 自身的严格性保持不变。
- 新增测试 `acr/test/AEAssist4.CombatRoutine.Fidelity/MatchLedgerTests.cs` 三条（账本往返 + 胜率、坏行报错带行号、报告同输入逐字相同且带判决语）。

## R7 验收

- [x] A1 可复现：同 tag 两次 `on` 跑出相同联赛序列与账。
  - 2026-11-20 读数：两个互不相交的目录各跑「播一代（budget=1）+ 一轮自对弈（budget=2, copies=2, `--self-play-matches=2`）」；`matches.jsonl`、`champion.json`、`log.jsonl`、联赛文件名全部 SHA-256 相同；`report.md` 除自述的两条路径外逐字相同（报告里写自己的落点，目录不同必然不同）。账本 `round=1`。
- [ ] A2 不劣：同一预算下自对弈冠军三集合计 ≥ 现搜索冠军，且无任一集成立地为负。
  - 2026-11-20 读数（`--budget=40`、`copies=20`，两臂）：`off` 臂冠军 `song-cut-lead-third-ms=13000` + `burst-step-skip-grace-ms=3000`，三集 Δratio 中位 `+0.588 % / +0.668 % / **−0.544 %**`（合计 +0.404 %，符号检验 p=0.013），**第三集显著为负**；`on` 臂该冠军被 G3 拒、回退到起点（三集恒 0）。
  - 结论：**不成立**。要么合计不如（on 回退），要么有一集显著为负（off）——两条臂都不满足 A2 的字面。负结果与三条候选修正见 `docs/ai-acr/negative-results.md`「自对弈 R7 验收」。
- [ ] A3 双尺子：至少一条「威力持平、窗伤害更好」的接受项，机制写进决策记录。
  - 2026-11-20 读数：这一轮的候选是「威力与伤害同时更好」（`Δpotency=+695`、`Δdamage=+975`），不是「威力持平」；**同批没有出现 A3 要的那种接受项**。G2 本身在冒烟与两臂里都按预期工作（同装配拒、威力涨伤害跌拒），缺的是"只在伤害上赢"的候选——搜索目前只看威力，构造不出这种动作。
- [x] A4 原则门：构造用例被拒。
  - `SelfPlayMatchTests` 三条（浪费 +1 但威力/伤害都赢仍拒、`burst-covered-gcds` 变低拒、两侧相等过）+ `HardSetTests` 六条（一点退步即拒、全不劣才过）；`search match --hard-set` 冒烟 `g4 fail … worst=-320 at=reference-101#1`。
- [x] A5 无回归：`off` 三轴逐位相同。
  - 2026-11-20 读数：同一命令跑两次、一次带 `--self-play=off` 一次不带，`log.jsonl` 与 `champion.json` SHA-256 相同（`7F51E196…`）；R6 的改动只在 `Search/`，`Scenario/`、`Kpi/` 与三轴求值路径没有 diff；快速门九步全绿。
  - 口径备注：R6 顺带把「冠军指纹已在联赛里」从报错改成跳过入库（读数会随尺子版本演进，重跑不该被卡死）；这是 `search run` 的入册行为，不涉及求值。
- [x] 同批更新 `acr/docs/ai-acr/search.md`（L2 一行与「下一步」表）、`negative-results.md`（若拒绝账里有可复用的负结果）。

**做完标志**：五条验收各有读数或测试，文档同批更新。
