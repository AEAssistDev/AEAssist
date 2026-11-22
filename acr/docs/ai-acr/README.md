> 回答什么问题 / 读者 / 不回答什么：本目录回答 AI 诗人包的现行形态；读者是维护 `src/AEAssist.ACR.BardAI/**` 与 `tools/AEAssist4.BardAI.Trainer/**` 的人；不回答行为契约（本包的能力名是 `combat-routine-ai-bard`，契约见 `openspec/specs/combat-routine-ai-bard/spec.md`；其余能力见 `openspec/specs/`）、目录导航（`src/AEAssist.ACR.BardAI/AGENTS.md`）与发布门禁（`../combat-routine-release-baseline.md`）。

> 代码行号会随重构失效；与当前工作树不一致时以符号名为准。

> 现行形态：候选由约束集生成 + 一个策略提供者接口（`IPolicyProvider`），包内不再有 L2 位策略、教师蒸馏或十余道手写优先级门。当下形状的入口是 [decision-path.md](decision-path.md)。[negative-results.md](negative-results.md) 只收录当前架构下仍能表达、且已用配对或读数复核过的排除项；实现已删除的方向不在那里。


# AI 诗人 ACR 文档索引

`AEAssist.ACR.BardAI` 的现行参考。`RotationId = "ai.bard"`（`BardAiRotationEntry.RotationId`）。每份文档只回答一个问题；同一事实只在一处定义，其余位置给链接。

另一条职业实现见 [机工士单体与群攻基线](machinist-baseline.md)。

## 读者与入口

| 你要做的事 | 先读 |
|---|---|
| 判断这一版打得好不好、缺口在哪 | [evaluation.md](evaluation.md) |
| 跑长任务、想让它更快 | [performance.md](performance.md) |
| 改一帧决策、加一条判据 | [decision-path.md](decision-path.md) |
| 查伤害 / DoT / 歌 / 开窗为什么这样算 | [valuation.md](valuation.md) |
| 调参数、跑训练、判「是不是杠杆」 | [tuning.md](tuning.md) |
| 让它自己找更优策略（没有外部参考） | [search.md](search.md) |
| 让系统自己发现策略、把实战与模拟的差距变成搜索项 | [strategy-discovery.md](strategy-discovery.md) |
| 改目标模型或接时间轴 | [targets-and-timeline.md](targets-and-timeline.md) |
| 改死亡 / 复活恢复 | [recovery.md](recovery.md) |
| 跑等价基线、复现门禁 | [verification.md](verification.md) |
| 抄一组当前读数 | 由 `eval --suite=selection --allow-research` 等命令现取 |
| 决定「这条方向要不要再试」 | [negative-results.md](negative-results.md) |
| 第一次读这个包 | [overview.md](overview.md) |
| 从头接一条训练改动、看阶段与顺序 | [workflow.md](workflow.md) |
| 接一个没有歌、也没有 DoT 的职业 | [workflow.md](workflow.md)「没有歌、没有 DoT 的职业怎么套」 |

## 文档

| 文档 | 一句话职责 | 回答的问题 |
|---|---|---|
| [evaluation.md](evaluation.md) | 五条原则、逐项指标与门槛、可测性缺口 | 这版打得好不好、哪一项还没测 |
| [overview.md](overview.md) | 范围、非目标、一帧流程图、名词表 | 这个包做什么、不做啥、一帧里谁先谁后 |
| [decision-path.md](decision-path.md) | 目标模块、判据归属、不变量 | 一条判据写在哪、为什么在那层 |
| [valuation.md](valuation.md) | 伤害 / DoT / 歌 / 窗的公式、单位、边界 | 这个数怎么来的、单位是什么 |
| [tuning.md](tuning.md) | 现行没有可训参数集；调参与「是不是杠杆」的判据，安全参数例外 | 哪些数能调、怎么调、什么算过 |
| [policy-values.md](policy-values.md) | 策略面每个值的含义、事实依据或推导式子、改动影响面 | 这些数为什么是这些数 |
| [targets-and-timeline.md](targets-and-timeline.md) | 目标模型、寿命估计、黑名单、时间轴消费；**副本轴（Boss 事实）与应对轴（我们的爆发时段）是两份文件** | 策略眼里的目标与环境是什么 |
| [recovery.md](recovery.md) | 死亡 / 复活状态机与恢复门 | 死了以后怎么回正轨 |
| [verification.md](verification.md) | 命令、等价基线、门禁、常见失败 | 改完怎么证明没改坏 |
| [performance.md](performance.md) | 墙钟账、已并行的位置、Debug/Release 差、GPU 为什么不做 | 时间花在哪、怎么让它更快 |
| [negative-results.md](negative-results.md) | 按主题归并的排除方向清单 | 哪些方向试过、为什么不再试 |
| [search.md](search.md) | 自主搜索：冠军-挑战者、两道闸、账目与护栏 | 没有外部参考时怎么继续变强、搜出来的收益凭什么信 |
| [strategy-discovery.md](strategy-discovery.md) | 实战与模拟的相位差距、策略基因组、rollout→regret→基因→蒸馏、未挖掘策略 | 训练为什么发现不了、怎么让它自己发现 |
| [workflow.md](workflow.md) | 开发流程：阶段、入口产物、退出判据、一次改动的循环、无歌无 DoT 职业的对照 | 从定职责到进游戏，按什么顺序做、每步什么算过、换个职业要换什么 |

## 单一出处

| 事实 | 唯一定义处 | 其它位置 |
|---|---|---|
| 五条原则、指标定义与门槛 | [evaluation.md](evaluation.md) | `AGENTS.md`、本索引只给链接 |
| KPI 的指标 id、公式、分母、采样时机与 JSON | [brd-kpi-v1.md](../contracts/brd-kpi-v1.md) | [evaluation.md](evaluation.md) 只写人读定义 |
| 相对门槛阈值 JSON（`R`、样本下限、bootstrap） | [brd-thresholds-v1.md](../contracts/brd-thresholds-v1.md) | [evaluation.md](evaluation.md) 只写判定规则，`R` 由 `eval kpi-thresholds` 现取 |
| 职业事实 JSON（动作 / 状态 / 量谱、`factsHash`） | [brd-facts-v1.md](../contracts/brd-facts-v1.md) | 代码对账见契约本身 |
| 影子价格 JSON（五个系数、NNLS、`pricesHash`） | 无（当前执行面没有这条链） | — |
| 续期价值 JSON（44 个特征、拟合值迭代、`utilityHash`） | 无（当前执行面没有这条链） | — |
| 默认通道与装配入口 | [decision-path.md](decision-path.md)「目标架构与装配」 | 其余文档只给链接 |
| 负结果的读法 | [negative-results.md](negative-results.md) 开头横幅 | 按主题归并；每条写方向 / 做法 / 结论，证据等级只有配对与读数两种 |
| 歌轴切歌时刻 | [valuation.md](valuation.md)「战歌覆盖」 | `AGENTS.md` 只给链接 |
| 团辅权重 θ | 无（不在当前参数面） | `valuation.md` 不引用 |
| DoT 倍率比阈值 R | 无（不在当前参数面） | `valuation.md` 用 `BardDotRefreshGate` 的净威力核算 |
| 开窗死区 D | 无（不在当前参数面） | `valuation.md` 不引用 |
| 开发流程的阶段、顺序与退出判据 | [workflow.md](workflow.md) | 各专题文档只给链接，不重复阶段表 |
| 基线与门禁命令 | [verification.md](verification.md)、`combat-routine-release-baseline.md` | [workflow.md](workflow.md) 只写「哪一步该跑哪一档」 |
| 基线读数 | 由 `eval --suite=selection --allow-research` 等命令现取 | 文档不留快照；[negative-results.md](negative-results.md) 只留复核时的那一组配对读数 |
| 排班项与五个标量的取值依据 | [policy-values.md](policy-values.md) | `AGENTS.md`、`tuning.md` 只给链接 |
| 训练目标函数（每 120 秒的加权威力、`WeightedPotency` 含哪些倍率、v2→v3 为什么不可比） | [objective-v3.md](../contracts/objective-v3.md)（旧契约存档 [objective-v2.md](../contracts/objective-v2.md)） | [workflow.md](workflow.md) 的 S3 只写「这一步该跑哪一档」；[evaluation.md](evaluation.md) 只写人读定义；换代账在 `openspec/changes/archive/2026-11-22-weighted-potency-objective/` |
| 策略基因组的维度与两个优化器的搜索面 | [strategy-discovery.md](strategy-discovery.md)、`acr/config/README.md` | [search.md](search.md) 写判据与闸门，不重复维度表 |

生产侧没有可调参数集；388 维两层线性（`PolicyLayout` / `PolicyWeights` / 意图 argmax）与 12 位位策略都不在代码中。**策略基因组在训练器侧落地**（`Genome/StrategyGenome.cs`：31 维声明、15 维有消费者可搜、16 维待接线），但它是离线搜索维，不参与生产决策——生产包内不装载任何模型。可调面是显式策略数据：`SchedulePlan` 的排班项（歌轴顺序与切歌提前量、爆发窗头之后的开关排班、绝峰箭暂缓条件、窗头未交齐前扣住的 DoT 续期），加上 `BardPolicyParameters` 的五个标量（三个执行面容差 `SongCutWeaveLeadMs` / `BurstStepSkipGraceMs` / `SongCutRetryMs`，两个措施面 gate `PpMinStacksToHold` / `PpProcGuardMs`），以及一个可选排班项 `WindowTailDot`；逐项取值与依据见 [policy-values.md](policy-values.md)。药水时点不在排班面，由 `BardPotionRule` 的起手期望判。带时间比较的判定条件不落成常数，由收益算术算。见 `openspec/changes/archive/2026-11-22-autonomous-planning-acr/design.md` §8.1。排除理由见 [negative-results.md](negative-results.md)。

## 事实形式

本目录只接受三种事实，其余一律删掉或改写成这三种之一：

1. **代码事实**：`GreedyCandidates.Collect` 的判据只有车道、可替换性、合法性与覆盖数（`Decision/GreedyCandidates.cs`）；织入上限 `MaxWeavesPerCycle = 2`（`Runtime/BardResolver.cs`）。
2. **命令读数**：`aggregate objective=<值>`（`eval --suite=selection --allow-research`，日期，本机，范围/场次）；单副本读数是 `eval scenario --allow-research` 的 `R` 中位。现值一律由命令现取，不落文档。
3. **测试断言**：`BardSafetyPolicy.TryGetForcedRefresh` 在双 DoT 只剩安全冗余时为真（军神段放宽到安全冗余）（`IronJawsOverrides` 计数在 `BardSafetyLayerTests`），命中即改判成判据指定的那一个。

会随 A8/B 改动的代码只写符号名，不写行号；行号的有效期与重钉清单见各文档顶部的锚定横幅。不写无出处的判断、不写演化史、不把同一读数抄两处。

