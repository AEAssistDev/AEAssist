# 自主搜索：自己和自己比

> 回答什么：怎么让包在**没有外部参考**的情况下继续变强（`search run` 的全部机制、闸门与账目）。
> 读者：要跑一次探索、或要判一条"搜出来的收益"能不能进生产的人。
> 不回答：逐拍该打哪个（[decision-path.md](decision-path.md)）、排班项现在的取值与依据（[policy-values.md](policy-values.md)）、怎么判一次改动（[tuning.md](tuning.md)）。

## 为什么要有这一层

FFLogs 参考集是**外部**尺子：它说"你和榜上的人差多少"，但 `artifacts/` 不进 git，参考集一丢就没有尺子（2026-11-19 就发生过一次，20 份 m2s 的身份数据只剩 `.tmp` 里一份旧 schema 的残片）。

自主搜索换一个比较对象：**上一轮的自己**。固定世界、固定副本、固定队友 buff，把可调面的一个数换掉，在同一批 parse 上配对比较。它不读参考侧的任何读数——参考序列只在同一个世界里重放一遍，用来保证两侧分母相同。于是：

- 参考数据丢了也照跑；
- 收益的定义从"比榜上高多少"变成"比上一轮的自己高多少"，不会被榜单的日间漂移污染；
- 每一条接受的账都能复现（同一个装配 + 同一份数据 + 同一个 `--paired` 命令）。

## 不是什么

- **不是全周期求解**。逐旋钮下降找不到"两个旋钮必须一起动"的收益；那属于 L2（`openspec/changes/archive/2026-11-22-autonomous-planning-acr/` 的 E2 离线求解），未做。**但"一次只动一个旋钮"已经不是唯一的形状**：`search run --optimizer=discrete` 在结构基因组（8 个团辅维 × 7 个标量）上做离散穷举 / 坐标下降，`--optimizer=cmaes` 对连续维做协方差自适应；两者的搜索面由 space 文件钉住（见 [`acr/config/README.md`](../../config/README.md)）。
- **不碰逐拍决策**。旋钮只覆盖排班面与标量面（见下表）。逐点后悔值归 `analyze deviation`，而且已经证明**逐点上界不可加**（[negative-results.md](negative-results.md) 的"局部精确解"），所以搜索不去拼那些上界。
- **不是调参**。搜索的对象是**策略数据**（`SchedulePlan` + `BardPolicyParameters`），不是权重；包内仍然没有可训参数集。

## 可搜的面

| 旋钮 | 落在哪 | 形状范围 |
|---|---|---|
| `song-cut-lead-first-ms` / `-second-` / `-third-` | `SchedulePlan.SongAxis[i].CutLeadMs` | `[0, 45000]`（歌 45 秒） |
| `song-cut-weave-lead-ms` | `BardPolicyParameters.SongCutWeaveLeadMs` | `[0, 2000]` |
| `burst-step-skip-grace-ms` | `BardPolicyParameters.BurstStepSkipGraceMs` | `[0, 10000]` |
| `burst-head-offset-raging` / `-battle-voice` / `-radiant-finale` / `-barrage` | `SchedulePlan.BurstHead[i].GcdOffset` | `[0, 3]` |
| `apex-raging-remaining-ms` / `apex-raging-cooldown-ms` | `SchedulePlan.ApexHold` 的两个门槛 | `[0, 30000]` |

出厂空间只开 7 个（三首切点、两个容差、绝峰箭两门槛），窗头槽位留空：它们与起手 plan 和 `first-use-offset` 相位耦合，单动一格读数的解释成本高于收益，等 L1 提案器带着上下文一起动。切歌重试那个容差 `BardPolicyParameters.SongCutRetryMs` 也不在这 7 个里——它的取值由 `trace` / `eval` 的六档实测钉死（见 [policy-values.md](policy-values.md)），指纹面已补齐（`song-cut-retry` 一行），所以配对复核能分辨它；把它放进搜索面仍是另一件事（要先有不止一个档位的配对证据）。

**闭集**：旋钮是枚举，不是 JSON 里的路径。路径式编辑器在 `SchedulePlan` 这种带可空子结构与按 id 排序的表上写错一格不会报错，只会静默改到别处——而搜索的结果恰恰长得像"涨了 0.2%"。

## 机制：冠军-挑战者 + 两道闸

一次 `search run` 是若干轮坐标下降。每轮从**本轮开始时的冠军**出发，逐旋钮、逐候选值：

1. 用这一个值造候选装配（只改它命名的那个数，指纹必然变；若指纹没变则记 `assembly-unchanged` 并跳过，不消耗评估）；
2. **拟合集**（默认 `reference`，lindwurm 20 份）上配对：同一批 parse 两侧各跑一遍，取逐副本 `ΔRatio`；
3. **第一道闸**：`median Δ > 0` 且精确双侧符号检验 `p ≤ 0.05`；
4. **确认集**（默认 `reference-101`，m1s 20 份）上配对：`median Δ ≥ 0` 且负向副本数不多于正向；
5. 两道闸都过才进候选池；同一旋钮里取拟合集中位 Δ 最大的值（相同则保留先声明的值）；
6. 一整轮没有任何旋钮被接受 → `converged`，停。

**为什么要两道闸**：拟合集上"显著为正"只说明这 20 个副本上不像噪声，但一批**挑出来的**改进天然偏向拟合集。第二道闸在另一批副本上要求不劣，靠运气赢的项在这里掉回去。这是"自己和自己比"里唯一诚实的那部分。

**没有 0.3% 闸门**：0.3% 低于 20 副本中位半宽（实测 0.38%–1.66%），拿它当闸门会同时挡掉真收益；判决只看配对 Δ 与符号检验（[tuning.md](tuning.md)）。

## 搜索的接受 ≠ 生产采纳

两道闸只说明「在这两条轴上不是噪声」，**不够进生产**。首轮实测（2026-11-19）就是这个反例：拟合 `reference` 与确认 `reference-101` 上都显著为正的冠军，在循环没读过的 `reference-102` 上整集转负，三集合并的正是靠两集撑着。归因是 `burst-step-skip-grace-ms` 5000 → 3000 单独就在第三集上明显为负——同一格容差在别的爆发节奏里少交两件开关。读数与判决见 [negative-results.md](negative-results.md) 的「自主搜索的首批候选」。

所以一条 `accepted` 进生产要另过三关：

1. **第三轴核对**：`--verify=<set>` 在循环从未读过的轴上再读一次（默认用法 `--verify=reference-102`）。它**只报告、不回灌**——看到负值不许回头改空间，那等于把这条轴也烧成训练集；
2. **KPI 读数**：`eval kpi` 看这条改动有没有把 `burst-window-actions` / `idle-*` / DoT 硬项推坏；
3. **一句话机制**：说得出「省下了哪一格、换来了哪一发」才写入生产；说不出就是拟合。

`accepted` 的 `median` 只是**相对上一轮自己**的 Δ，不能与 FFLogs 的 `R` 相加，也不能跨轮累加。

## 命令

```powershell
# 默认：从出厂装配出发，拟合 reference、确认 reference-101，20 副本，8 线程，预算 80 次配对评估
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll search run `
  --space=acr/config/search-space.json --generated-on=2026-11-19 `
  --copies=20 --threads=8 --budget=80 `
  --log=artifacts/search/champion-log.jsonl --champion-out=artifacts/search/champion.json

# 从上一轮冠军继续（冠军文件就是 `PolicySnapshot`，可以直接拿去做配对复核）
... search run --space=acr/config/search-space.json --generated-on=2026-11-20 `
  --champion=artifacts/search/champion.json ...

# 复核一条接受：冠军 vs 上一轮冠军，走正式配对口径
... eval scenario --paired=artifacts/search/champion.json --sets=reference,reference-101 --copies=20

# 事后核对（只报告，不回灌）：跑完再在一条循环没读过的轴上读一次冠军
... search run --space=acr/config/search-space.json --generated-on=2026-11-19 --verify=reference-102
```

退出码：`0` 跑完（**不管有没有接受任何一项**）；`2` 参数错误、空间文件不合规、数据缺失、封存集被写进 `--fit/--select/--verify`、`--verify` 与 `--fit/--select` 撞集。

必给 `--generated-on=<yyyy-mm-dd>`：日志里不许有墙钟，同一份空间 + 同一批数据跑两次要得到逐字节相同的账。

## 账目

`--log` 是 JSONL：一行一次尝试（`kind: trial`），末行是汇总（`kind: summary`）。

| 字段 | 含义 |
|---|---|
| `round` / `knob` / `value` | 第几轮、哪个旋钮、试的哪个值 |
| `fitMedian` / `fitPValue` / `fitNegative` / `fitCount` | 拟合集的中位 Δ、符号检验 p、负向副本数、参与配对的副本数 |
| `selectMedian` / `selectPValue` / `selectNegative` | 确认集同上（没跑到确认集时为 `null`，不是 0） |
| `decision` / `reason` | `accepted` / `rejected` / `skipped` / `budget`；原因短句（`fit-not-significant`、`select-negative`、`assembly-unchanged`、`budget-exhausted`） |
| `candidateHash` / `championHash` | 候选与本轮冠军的装配指纹（`PolicyAssembly.Hash`） |

汇总行另记：空间路径、两集、副本数、`landscape`、约束档、线程、预算、`evaluations`、`converged`、接受/拒绝条数、起止指纹、冠军的旋钮值、`skippedKnobs`，以及 `verify`（给了 `--verify` 才有）：集合名、副本数、中位 Δ、p、正负计数、决策改变数。没跑过的项写 `null`，不写 0。

## 反过拟合护栏

| 护栏 | 落点 |
|---|---|
| 三集分工固定：拟合 `reference`、确认 `reference-101`、**封存 `reference-102` 与 `heldout-*` 永不参与搜索** | `SearchCommand.Request.GuardSet`（写进 `--fit/--select` 直接退出 2） |
| 每次尝试都记账，接受的是"第 N 次里的一个"这件事永远可查 | `champion-log.jsonl` 的 `evaluations` 与 `round` |
| 接受必须在第二批副本上复现 | 确认集闸门 |
| 接受只是提案：必须再过一条循环没读过的轴 | `--verify=<set>`（报告进汇总行，不回灌；封存集仍拒） |
| 冠军自比必须精确 0（自检工具没把噪声当信号） | `--paired-allow-same` 跑冠军配自己，Δ 全 0 |
| 一条接受要能一句话说清机制 | 人读环节：`reason` 只是机器短句，进生产前要在 `negative-results.md` / PR 里写机制 |
| 禁止按副本 ID 特判 | 代码评审：策略数据里没有"哪个副本"这个维度，出现即拒 |

**读数的读法**：`accepted` 里的 `median` 是**相对上一轮自己**的 Δ，不能与 FFLogs 的 `R` 相加，也不能跨轮累加成"总共涨了多少"——每一轮的基线不同。要一个绝对数，跑 `eval scenario` 的 `R`。

## 下一步

| 层 | 内容 | 状态 |
|---|---|---|
| L0 | 坐标下降 + 二阶扰动：旋钮逐个扫、可选的 (i, j) 组合复扫 | 坐标下降已落地（本文）；组合复扫未做。**结构基因组与 `search run --optimizer=discrete\|cmaes` 已落地**：离散维穷举、连续维交给 CMA-ES |
| L1 | regret 驱动提案：`analyze deviation` 的逐点账聚成"哪个旋钮在哪个副本上抖"，只用来**提候选**，不直接接受 | 已落地（`--regret=`，只排顺序） |
| L2 | 自对弈联赛（`openspec/changes/archive/2026-11-22-self-play-policy/`）：同代冠军互相配对，G1 威力 / G2 严格窗伤害 / G3 原则账 / G4 困难样本 | R1–R6 落地；R7 两臂读数已出，A2/A3 不成立（负结果在案） |
| 应对轴 | `solve response`：换**世界**而不是换装配，搜爆发窗落在哪（见下一节） | 两段已落地；窗位判决：在威力尺子下不可优化 |

L1 与 L2 都必须回到同一套闸门：拟合集显著 + 确认集不劣 + 账目可查。换提案器不换判据。

## L2：自己和自己对抗

搜索的上限与对手都来自 FFLogs：参考序列既是判据的分子，也是"什么算好"的唯一来源。版本初期那批日志本身未必最优，于是 L2 换对手——同一套世界、同一批副本上，让**自己这一代冠军和上一代祖先**配对：

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll search run --space=acr/config/search-space.json `
  --generated-on=2026-11-20 --fit=reference --select=reference-101 --copies=20 `
  --league=artifacts/self-play/default/league --tag=default `
  --self-play=on --self-play-matches=3 [--hard-set=artifacts/self-play/default/hard-set.json]
```

- 对手按 PFSP 抽：`w_i ∝ (1 − 胜率_i)²`，胜率来自 `matches.jsonl`（成员赢 = 候选被拒）。
- 四道门：G1 威力不劣、G2 **严格**窗伤害更好（`median ΔDamageDealt > 0`）、G3 六条原则账、G4 困难样本逐点不劣。全过才提升；任何一场被拒就回退到起点。
- 产物在 `artifacts/self-play/<tag>/`：`matches.jsonl`（一行一场）、`report.md`（联赛曲线、接受项、对阵、困难样本）。
- `--self-play=off`（缺省）不跑这一轮，行为与接入前逐位相同；`on` 需要 `--league`，因为对手就是成员。
- 注意：G2 是**严格**的，所以"威力涨、伤害跌"的候选会被拒——这是刻意的：fitness 看不见乘区，只看威力就会把爆发从队伍窗里挪出去。
- 2026-11-20 的 R7 两臂读数（`--budget=40`、`copies=20`）值得记住：两道闸放进来的冠军在三集上是 `+0.588 % / +0.668 % / −0.544 %`（第三集显著为负），自对弈一轮以 G3 拒了它（`dot-clip-per-min` +0.9 s/min、`burst-covered-gcds` −9、`burst-window-actions` +13），冠军回退起点。也就是说 A2「自对弈冠军不劣于搜索冠军」**不成立**，但拒绝的理由是对的：见 [negative-results.md](negative-results.md) 的「自对弈 R7 验收」。

## L1：regret 只排顺序

`analyze deviation` 会把每个决策点"如果换成另一个候选，整场威力差多少"算出来。直觉上这该直接告诉搜索"该动哪个旋钮"——但这条路在本仓已经证伪过一次：逐点上界**不可加**（`dot-refresh` 单点 +2.35%、`burst-gcd` 单点 +2.24%，两条同时采纳反而 −0.94%）。所以 L1 只做一件事：

```powershell
search run --space=acr/config/search-space.json --generated-on=2026-11-19 --regret=artifacts/reports/analysis/m4-deviation.json
```

把报告里的逐点后悔值按**动作**归到"哪个旋钮能改它"，按证据强度（正点数 → 最大 Δ）排出一个尝试顺序，本轮坐标下降照这个顺序走。三条硬边界：

| 边界 | 为什么 |
|---|---|
| 不否决旋钮：没被点到的照旧排在后面跑 | 报告只覆盖它抽到的那些决策点，没被点到不等于没收益 |
| 不给候选值：值仍然来自 `search-space.json` | "这一格该换动作"推不出"这个门槛该改成 9000 还是 13000" |
| 不参与判决：两道闸与 `--verify` 一点不改 | 提案器换来换去都不能换判据 |

映射表（动作 id → 旋钮）在 `Search/RegretProposal.cs`：三首歌 → 三个切点，四个窗头 → 四个槽位，绝峰箭 → 两个门槛。其余动作（爆裂箭、辉煌箭、碎心箭、DoT 三连……）**没有旋钮**，它们在报告里被单独列成 `no-knob:`，意思很明确——那不是搜索能修的，要么改算术（像鹰眼顶掉那样进 `BardExpectedGain`），要么承认它是已知读数。

## 换世界：`solve response`（应对轴求解）
`search run` 换的是**装配**（歌轴切点、窗头槽位、两个容差），世界不动；`solve response` 换的是**世界**——爆发窗落在哪。两者的判据不能混：

| | `search run` | `solve response` |
|---|---|---|
| 变量 | `SchedulePlan` / `BardPolicyParameters` | 先应对轴的 `burstWindows`（`responses/<id>.json`，不是副本轴），再同一批排班字段 |
| 拼法 | 用 `PolicyAssembly` 造候选装配 | 用 `AxisFileWriter` 把候选窗写进轴文件副本 |
| 评估 | `PairedEvaluator`（同一世界、两份装配） | `AxisEvaluator`（同一装配、两份世界）→ `PairedEvaluator(axisFile:)`（同一世界、两份装配） |
| 目标函数 | 逐副本 `ΔRatio` | 逐副本 `ΔPolicyPotency` |
| 为什么 | 世界相同，分母相同 | 窗位一挪参考侧威力本来就变，Ratio 的分母跟着候选动 |

**为什么目标换成威力**（口径：v2 的"原始总威力"，历史论证保留）：objective-v2 口径下目标不含增伤倍率，而 `R` 是相对参考重放的比例。求应对轴时参考动作还在同一个世界里重放，支援窗一挪它的伤害也变——继续拿 `R` 当目标函数，等于让分母跟着候选走。**v3 换了尺子，这段的前提不再成立**：`WeightedPotency` 把支援窗倍率乘进分子，参考侧威力本来就该随窗动，`ΔPolicyPotency` 不再天然可比；`solve response` 还没在 v3 尺子上重跑，结论未复验。

**它不是单段搜索，是两段**：① 换世界（窗位），② 换装配（歌轴切点、窗头槽位、绝峰门槛），第二段把世界钉死在第一段的冠军轴上（`PairedEvaluator` 的 `axisFile`）。①一条窗位都没过闸时**保留原轴的窗**继续跑②——因为这个世界挪窗只会与固定周期的队友增伤错位（见下）。写文件的判据是"两段各自成立"：`adopted = 窗位过闸 || 装配有接受项`；`--verify` 读的是**合并后**的"解出的轴 + 解出的装配"对"原轴 + 出厂装配"。第二段默认开，`--no-solve-assembly` 可关。

**当前读数（2026-11-20，m1s 轴，5 副本/档，`--budget=14`）**：`shift=+0`（周期改成 120 s，轴原本 122.1 s）配对中位 **−0.410%**（2 正 3 负）、`shift=+5000` **−0.850%**（2 正 3 负），两条都被第一道闸拒 → `windows none … keeping the axis windows`；第二段 `accepted=0 evaluations=14 converged=no` → `written=no`。两段都如实报空，没有把负收益写成文件。

**两道闸不再复用同一批副本（R6.4）**：每集只带一条轴，换集等于换世界，所以原先 `--fit` 与 `--select` 在实际跑的时候常常是同一批副本——裁判兼职运动员。现在 `solve response` **默认切分**：不给 `--select` 时，select 集取自 fit 集、偏移 `+copies`，即 fit 读 rank 序前 N 份、select 读接着的 N 份；要手工指定时用 `--fit-offset=` / `--select-offset=`，两段区间重叠直接退出 2。实测（`--copies=8`，lindwurm `reference@0`/`reference@8`、m1s `reference-101@0`/`reference-101@8`）：lindwurm `shift=+0` fit 中位 **−0.030%**（3 正 5 负）、m1s `+0` **+0.025%**（4 正 4 负）、`+5000` **−0.493%**，**仍然没有窗位过闸** ⇒ R6.1 的结论不是同批评分造成的假阳性。m2s 当时跑不了：它缺的不是第二道闸，是数据（唯一数据集 `reference-102` 被封存，`GuardSet` 硬拒）。**2026-11-20 已补**：`reference-102-dev`（m2s 榜单 ranks 22–60 的 20 份，见 [workflow.md](workflow.md) 的「m2s 轴上的开发集」）现在可以进 `--fit` / `--select`，三个轴各自的开发集是 `reference` / `reference-101` / `reference-102-dev`。

**为什么挪不动，而且挪动之后还是没动**：队友给玩家的支援窗原本是**固定周期** `[5 s, 25 s)` every 120 s（`SimulatedPartySpec.Default`），应对轴里的 `burstWindows` 只影响诗人"知不知道窗在哪"，所以挪窗只会与那条固定窗口错位。G3 已经把这条世界事实补齐了（`SimulatedPartySpec.SupportWindows` 绝对时刻表 + `profile-v2` 指纹 + `solve response --party=follow`，两侧对称地按各自那条轴铺支援窗），但**读数一位没动**：支援窗只经 `DamageMultiplierFor` 乘进伤害，而 fitness 是原始威力（objective-v2 §6），策略也没有任何"队友支援窗"的观测量。结论写在 `negative-results.md`：**只要尺子还是威力，窗位与团辅对齐就不是可优化量**；要让它变成可优化量，只能把目标换成含队伍贡献的口径（第二代目标函数，要新的门槛与基线）。**（口径：以上是 v2 原始威力尺子下的判决。v3 的 `WeightedPotency` 已把队伍支援倍率乘进分子，前提变了——但 `solve response` 尚未在 v3 上重跑，这条负结果只算 v2 的历史结论，不是现行读数。）**

在那之前，`solve response` 的用途只有两个且是诚实的：**验证现状窗位已经是对齐的**（候选一旦偏离就掉读数），以及**解出这张副本自己的爆发排班**（第二段）。R3/R4 已按这个口径收口：两段都如实报空、不写文件，判决在 `openspec/changes/archive/2026-11-22-fight-and-response-axis/tasks.md` 与 `negative-results.md`，等目标函数换代再开。
