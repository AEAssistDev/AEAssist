# AI 诗人 ACR 文档索引

`acr/src/AEAssist.ACR.BardAI`（`RotationId = "ai.bard"`，`BardAiRotationEntry.RotationId`）与离线工具（`acr/tools/AEAssist4.BardAI.Trainer`、`acr/tools/AEAssist4.BardAI.Research`）的现行文档索引。行为契约见 `../../openspec/specs/combat-routine-ai-bard/spec.md`，发布门禁见 `../combat-routine-release-baseline.md`。

其他职业实现见 [机工士 PvE 基线](machinist-baseline.md)、[战士 PvE 循环](warrior-baseline.md) 与 [白魔法师 PvE 基线](white-mage-baseline.md)。

## 文档分工

| 文档 | 职责 |
|---|---|
| [overview.md](overview.md) | 范围、非目标、一帧决策顺序与术语表 |
| [decision-path.md](decision-path.md) | 模块装配、判据归属表与硬不变量 |
| [valuation.md](valuation.md) | 伤害、DoT、战歌、灵魂之声的闭式估值公式与边界 |
| [policy-values.md](policy-values.md) | `SchedulePlan` 排班项与 `BardPolicyParameters` 三项执行容差的现值、依据与指纹 |
| [targets-and-timeline.md](targets-and-timeline.md) | 目标模型、寿命估计、DoT 黑名单、副本轴与应对轴消费 |
| [recovery.md](recovery.md) | 死亡/复活状态机、爆发保持、尾声门、歌复唱网格摆位与恢复矩阵 |
| [evaluation.md](evaluation.md) | 五原则、KPI 定义、相对门槛、测量状态与目标函数原则 |
| [tuning.md](tuning.md) | 策略数据面、安全参数例外与逐副本配对判决口径 |
| [search.md](search.md) | 自主搜索（`search run`）、两道闸、账目、反过拟合护栏与应对轴求解（`solve response`） |
| [strategy-discovery.md](strategy-discovery.md) | 策略基因组、只读归因（`PolicyAttribution`）、库存与缺口诊断（`analyze inventory`/`gaps`）与表达边界 |
| [verification.md](verification.md) | 构建、验证命令、等价基线、门禁与常见失败排查 |
| [performance.md](performance.md) | 离线训练/评估墙钟账、并行边界与分配约束 |
| [negative-results.md](negative-results.md) | 现行硬边界与已排除方向表 |
| [workflow.md](workflow.md) | 从定职责到真机验收与版本升级的阶段流程，以及无歌无 DoT 职业适配 |

## 单一出处

| 事实 | 唯一定义处 |
|---|---|
| 现行训练目标函数（`ObjectiveValue` / `RatedPotency`） | [objective-v4.md](../contracts/objective-v4.md) |
| KPI 指标 id、公式、分母与 JSON schema | [brd-kpi-v1.md](../contracts/brd-kpi-v1.md) |
| 相对门槛 JSON schema 与消费规则 | [brd-thresholds-v1.md](../contracts/brd-thresholds-v1.md) |
| 职业事实 JSON 与 `factsHash` | [brd-facts-v1.md](../contracts/brd-facts-v1.md) |
| 动作与机制数值外部核对 | [ffxiv-mechanics-crosscheck.md](../ffxiv-mechanics-crosscheck.md) |
| 搜索空间配置文件说明 | [acr/config/README.md](../../config/README.md) |

## 架构摘要

- **生产无模型文件**：决策路径为「约束集展开合法候选（`BardCatalog` + `GreedyCandidates` + `BardCandidateGate`）→ 闭式即时收益（`BardExpectedGain`）→ 策略选择（`IPolicyProvider`，默认 `GreedyPolicy`）+ 排班强交（`BardScheduler` / `BardScheduleArbiter`）+ 安全层改判（`BardSafetyPolicy`）」。
- **显式策略数据**：仅包含 `SchedulePlan`（歌轴、爆发窗头、绝峰暂缓、窗头扣留、可选窗尾 DoT）与 `BardPolicyParameters`（`SongCutWeaveLeadMs` / `BurstStepSkipGraceMs` / `SongCutRetryMs`）。`PitchPerfectHoldRule` 为默认开启职业机制，不属策略数据。
- **规划内核位置**：规划数据结构与内核位于 `acr/src/AEAssist.ACR.BardAI/Planning/` 与 `Bard/`；离线研究搜索位于 `acr/tools/AEAssist4.BardAI.Research/`；训练与验收工具位于 `acr/tools/AEAssist4.BardAI.Trainer/`。
