> 回答什么问题 / 读者 / 不回答什么：本目录回答 AI 诗人包的现行形态与目标架构；读者是维护 `src/AEAssist.ACR.BardAI/**` 与 `tools/AEAssist4.BardAI.Trainer/**` 的人；不回答行为契约（本包的能力名是 `combat-routine-ai-bard`，契约见 `openspec/specs/combat-routine-ai-bard/spec.md`；其余能力见 `openspec/specs/`）、目录导航（`src/AEAssist.ACR.BardAI/AGENTS.md`）与发布门禁（`docs/combat-routine-release-baseline.md`）。

> 代码行号锚定 2026-11-06 的 T4 切换（两层架构上线、旧束搜索链整链删除）。行号仍会随重构失效；与当前工作树不一致时以符号名为准。

> 现行形态：L1 精确收益贪心 + L2 十位二值指挥（T4 起）。本目录里凡是描述束搜索、规划器桥、窗口规划、oGCD 档位的段落，都是 **T4 之前的形状**，作为历史与负结果的证据保留，不描述当下代码。当下形状的入口是 [decision-path.md](decision-path.md) 与 [T4 切换方案](../plans/2026-11-06-bard-t4-switch.md)。


# AI 诗人 ACR 文档索引

`AEAssist.ACR.BardAI` 的现行参考。`RotationId = "ai.bard"`（`BardAiRotationEntry.RotationId`）。每份文档只回答一个问题；同一事实只在一处定义，其余位置给链接。

## 读者与入口

| 你要做的事 | 先读 |
|---|---|
| 判断这一版打得好不好、缺口在哪 | [evaluation.md](evaluation.md) |
| 看彻底改造之后的形状（含训练器工程） | [target-architecture.md](target-architecture.md) |
| 决定「这条规则要不要改成效用值、能不能学」 | [utility-model.md](utility-model.md) |
| 跑长任务、想让它更快 | [performance.md](performance.md) |
| 想省掉 MC/ceiling 的前缀重放 | [prefix-replay.md](prefix-replay.md) |
| 改一帧决策、加一条判据 | [decision-path.md](decision-path.md) |
| 查伤害 / DoT / 歌 / 开窗为什么这样算 | [valuation.md](valuation.md) |
| 调参数、跑训练、判「是不是杠杆」 | [tuning.md](tuning.md) |
| 改目标模型或接时间轴 | [targets-and-timeline.md](targets-and-timeline.md) |
| 改死亡 / 复活恢复 | [recovery.md](recovery.md) |
| 跑等价基线、复现门禁 | [verification.md](verification.md) |
| 抄一组当前读数 | [readings.md](readings.md) |
| 决定「这条方向要不要再试」 | [negative-results.md](negative-results.md) |
| 查「收口时还欠什么」 | [open-gaps.md](open-gaps.md) |
| 第一次读这个包 | [overview.md](overview.md) |
| 看生产现状、职业机制与学习策略改造的决策（含现行计划入口） | [bard-redesign-brief.md](bard-redesign-brief.md) |

## 文档

| 文档 | 一句话职责 | 回答的问题 |
|---|---|---|
| [evaluation.md](evaluation.md) | 五条原则、逐项指标与门槛、可测性缺口 | 这版打得好不好、哪一项还没测 |
| [target-architecture.md](target-architecture.md) | 目标态分层、工程拆分、构建期生成、训练器模块与命令 | 改造之后长什么样、数据怎么流 |
| [utility-model.md](utility-model.md) | 规则的五类分诊、效用函数 `U = Exact + Π + V − Mask`、option 尺度、负结果的读法、不退化四道锁 | 哪条规则能改成效用值、哪一项能学、学坏了怎么退 |
| [overview.md](overview.md) | 范围、非目标、一帧流程图、名词表 | 这个包做什么、不做啥、一帧里谁先谁后 |
| [decision-path.md](decision-path.md) | 目标模块、判据归属、不变量 | 一条判据写在哪、为什么在那层 |
| [valuation.md](valuation.md) | 伤害 / DoT / 歌 / 窗的公式、单位、边界 | 这个数怎么来的、单位是什么 |
| [tuning.md](tuning.md) | `BardTuning` 字段表、训练命令、门禁、安全参数例外 | 哪些数能训、怎么训、什么算过 |
| [targets-and-timeline.md](targets-and-timeline.md) | 目标模型、寿命估计、黑名单、时间轴消费 | 策略眼里的目标与环境是什么 |
| [recovery.md](recovery.md) | 死亡 / 复活状态机与恢复门 | 死了以后怎么回正轨 |
| [verification.md](verification.md) | 命令、等价基线、门禁、常见失败 | 改完怎么证明没改坏 |
| [performance.md](performance.md) | 墙钟账、已并行的位置、Debug/Release 差、GPU 为什么不做 | 时间花在哪、怎么让它更快 |
| [prefix-replay.md](prefix-replay.md) | 前缀重放的现状、为什么不能只快照世界、两条可行路线 | MC/ceiling 的重放怎么省 |
| [readings.md](readings.md) | 当前基线读数（一组） | 现在的分数是多少 |
| [negative-results.md](negative-results.md) | 已排除方向 ADR | 哪些方向试过、为什么不再试 |
| [open-gaps.md](open-gaps.md) | 未关闭缺口登记（审计产物） | 还欠什么、证据在哪、关掉要做什么 |

## 单一出处

| 事实 | 唯一定义处 | 其它位置 |
|---|---|---|
| 五条原则、指标定义与门槛 | [evaluation.md](evaluation.md) | `AGENTS.md`、本索引只给链接 |
| KPI 的指标 id、公式、分母、采样时机与 JSON | [brd-kpi-v1.md](../contracts/brd-kpi-v1.md) | [evaluation.md](evaluation.md) 只写人读定义 |
| 相对门槛阈值 JSON（`R`、样本下限、bootstrap） | [brd-thresholds-v1.md](../contracts/brd-thresholds-v1.md) | [readings.md](readings.md) 只抄 `R`，[evaluation.md](evaluation.md) 只写判定规则 |
| 职业事实 JSON（动作 / 状态 / 量谱、`factsHash`） | [brd-facts-v1.md](../contracts/brd-facts-v1.md) | [target-architecture.md](target-architecture.md) 只写分层，代码对账见契约本身 |
| 影子价格 JSON（五个系数、NNLS、`pricesHash`） | [brd-prices-v1.md](../archive/contracts/brd-prices-v1.md)（**D3 已中止、代码已删（R4.3）**，历史契约归档） | [target-architecture.md](target-architecture.md) 只写分层 |
| 续期价值 JSON（44 个特征、拟合值迭代、`utilityHash`） | [brd-utility-v1.md](../archive/contracts/brd-utility-v1.md)（**D4 已中止、代码已删（R4.3）**，历史契约归档） | [target-architecture.md](target-architecture.md) 只写分层 |
| 默认通道与装配入口 | [decision-path.md](decision-path.md)「目标架构与装配」 | 其余文档只给链接 |
| 效用函数的形式与五项组成 | [utility-model.md](utility-model.md)「效用函数的形式」 | 计划与目标架构只给链接 |
| 负结果的「否定 / 未否定」对照 | [utility-model.md](utility-model.md)「负结果的正确读法」 | [negative-results.md](negative-results.md) 只留假设 / 读数 / 结论 |
| 歌轴切歌时刻 | [valuation.md](valuation.md)「战歌覆盖」 | `AGENTS.md`、计划文档只给链接 |
| 团辅权重 θ | [tuning.md](tuning.md) 参数表 | `valuation.md` 只用符号 θ |
| DoT 倍率比阈值 R | [tuning.md](tuning.md) 参数表 | `valuation.md` 只用符号 R |
| 开窗死区 D | [tuning.md](tuning.md) 参数表 | `valuation.md` 只用符号 D |
| 基线读数 | [readings.md](readings.md) | 其它文档只给链接；Negative-results 只抄被否决方向的对照读数 |

已停用的 388 维两层线性（`PolicyLayout` / `PolicyWeights` / 意图 argmax）不是现行事实：生产基因组是 `BardTuning`（10 维），388 维布局与它的解码路径已随 X1 删除，`weights.json` 已删除。决策见 `docs/archive/plans/2026-10-25-bard-ai-refactor-and-learning.md` §0.1 与 §3.4，历史读数在 [negative-results.md](negative-results.md)。

## 事实形式

本目录只接受三种事实，其余一律删掉或改写成这三种之一：

1. **代码事实**：`BardDirective.BitCount = 10`（`Directive/BardDirective.cs`）；L1 的递进上限 `MaxWeavesPerCycle = 2`（`BardTwoLayerResolver`）。
2. **命令读数**：`aggregate objective=<值>`（`eval --suite=selection --allow-research`，日期，本机，范围/场次）；现值见 [readings.md](readings.md)。两层的读数是 `eval two-layer --allow-research` 的 `R` 中位。
3. **测试断言**：`BardSafetyPolicy.MustRefresh` 在军神 + 双 DoT 只剩安全冗余时为真（`IronJawsOverrides` 计数在 `TwoLayerSafetyTests`），命中即改判成交出伶牙俐齿。

会随 A8/B 改动的代码只写符号名，不写行号；行号的有效期与重钉清单见各文档顶部的锚定横幅。不写无出处的判断、不写演化史（演化史在 `docs/archive/plans/`）、不把同一读数抄两处。
