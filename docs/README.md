# AEAssist4 文档索引

| 内容 | 位置 |
|---|---|
| 系统在某种输入下应当怎么表现（WHEN/THEN） | `openspec/specs/<capability>/spec.md` |
| 系统由什么组成、谁依赖谁、一帧里谁先谁后 | `docs/architecture.md` |
| 某个目录里有什么、改时的本地约定 | 该目录或最近祖先的 `AGENTS.md` |
| 跨领域现行参考（发布基线、格式、性能、术语、外部研究） | 本目录 |
| 仓库维护规范（文档、注释与 i18n、图） | `docs/conventions/` |
| 当前正在执行的计划 | `docs/plans/`（没有现行计划时为空） |
| 一次变更的过程与设计史 | `openspec/changes/archive/`、`docs/archive/` |

`docs/` 只放现行参考；历史快照在 `docs/archive/`，**不作为依据**。`docs/plans/` 只保留当前正在执行的计划，完成后移入 `docs/archive/plans/`；`history/`、`design/` 不设。

## `AGENTS.md` 索引

`AGENTS.md` 只覆盖重要目录：工程根、Core 的框架机制层与主要业务子系统、测试与工具工程根。其余目录由父级文档的目录表、代码地图 `.dsh/codemap/CODE_MAP.md` 与代码注释覆盖。规则见 [documentation.md](conventions/documentation.md)。

| 目录 | 文档 |
|---|---|
| 仓库根 | [AGENTS.md](../AGENTS.md) |
| `src/AEAssist4/` | [AGENTS.md](../src/AEAssist4/AGENTS.md) |
| ↳ `Framework/` | [AGENTS.md](../src/AEAssist4/Framework/AGENTS.md) |
| ↳↳ `MemApi/` | [AGENTS.md](../src/AEAssist4/Framework/MemApi/AGENTS.md) |
| ↳ `Modules/CombatRoutine/` | [AGENTS.md](../src/AEAssist4/Modules/CombatRoutine/AGENTS.md) |
| ↳↳ `Scheduling/` | [AGENTS.md](../src/AEAssist4/Modules/CombatRoutine/Scheduling/AGENTS.md) |
| `src/AEAssist4.CombatRoutine.Contracts/` | [AGENTS.md](../src/AEAssist4.CombatRoutine.Contracts/AGENTS.md) |
| `src/AEAssist4.ImGuiEx/` | [AGENTS.md](../src/AEAssist4.ImGuiEx/AGENTS.md) |
| `src/AEAssist4.Analyzers/` | [AGENTS.md](../src/AEAssist4.Analyzers/AGENTS.md) |
| `src/AEAssist4.BardAI.Codegen/` | [AGENTS.md](../src/AEAssist4.BardAI.Codegen/AGENTS.md) |
| `src/AEAssist4.Loader/` | [AGENTS.md](../src/AEAssist4.Loader/AGENTS.md) |
| `src/AEAssist.ACR.BardAI/` | [AGENTS.md](../src/AEAssist.ACR.BardAI/AGENTS.md) |
| `test/AEAssist4.Simulation/` | [AGENTS.md](../test/AEAssist4.Simulation/AGENTS.md) |
| `test/AEAssist4.Simulator/` | [AGENTS.md](../test/AEAssist4.Simulator/AGENTS.md) |
| `test/AEAssist4.CombatRoutine.Tests/` | [AGENTS.md](../test/AEAssist4.CombatRoutine.Tests/AGENTS.md) |
| `test/AEAssist4.BardAI.Fidelity/` | [AGENTS.md](../test/AEAssist4.BardAI.Fidelity/AGENTS.md) |
| `test/AEAssist4.Planner.Tests/` | [AGENTS.md](../test/AEAssist4.Planner.Tests/AGENTS.md) |
| `tools/AEAssist4.BardAI.Data/` | [AGENTS.md](../tools/AEAssist4.BardAI.Data/AGENTS.md) |
| `tools/AEAssist4.BardAI.Trainer/` | [AGENTS.md](../tools/AEAssist4.BardAI.Trainer/AGENTS.md) |
| `tools/AEAssist4.Planner.Cli/` | [AGENTS.md](../tools/AEAssist4.Planner.Cli/AGENTS.md) |

## 现行参考

- [ai-acr/README.md](ai-acr/README.md) — AI 诗人 ACR 的索引：范围、判据归属、估值、调参、目标/时间轴、恢复、验证、性能、读数、负结果、效果评估、目标架构、效用面与未关闭缺口（单一职责文档集）。
- [architecture.md](architecture.md) — 三条接入路径、DI 组合根、每帧管线、游戏数据访问层。
- [combat-routine-release-baseline.md](combat-routine-release-baseline.md) — 发布门禁命令与 CI、ACR 支持范围。
- [combat-routine-timeline-format.md](combat-routine-timeline-format.md) — 外部时间轴 JSON 格式。
- [combat-routine-performance.md](combat-routine-performance.md) — 性能基线与复现路径。
- [combat-routine-capacity-and-overflow.md](combat-routine-capacity-and-overflow.md) — 固定容量 profile 表。
- [combat-routine-package-authoring.md](combat-routine-package-authoring.md) — ACR 作者参考。
- [combat-routine-simulator-fixtures.md](combat-routine-simulator-fixtures.md) — 模拟器的 Bard 场景与替身降级形态。
- [simulation-add-a-job.md](simulation-add-a-job.md) — 在模拟世界里新增职业的步骤。
- [world-probe.md](world-probe.md) — 真机世界探针：`WORLD` 日志字段、采集流程与逐字段对照。

## 当前计划

- [诗人战斗算法攻坚与工程解耦计划](<plans/2026-11-04-bard-algorithmic-and-structural-roadmap.md>) — Phase 1–4：消解 23 条只读 KPI 门的 `REGRESSION` 读数（团辅对齐与剪 DoT 治理）、PlannerState 扩容、BardPlannerBridge 三职责拆分与实机高保真验收；Phase 2 的 `data ingest` / `data reference` 已实装；§五 登记实测读数与常红集。
- [训练闭环重建计划](<plans/2026-11-04-bard-training-loop-rebuild.md>) — P0–P3：先证明训练产物被生产消费（当前**没有**权重注入路径、模型 `certification=0` 恒不命中）、再修实验装置、再做 20–50 个同父候选决策样本、最后才谈训练加速；含三条"读数不动"的负数结果与四个待评审决策点。
- [诗人 Top20 交付计划](<plans/2026-11-01-bard-top20-delivery-plan.md>) — W0 到 W6 七个阶段与各自的退出条件；主判据是逐副本 `P_effective` 比值 R，旧策略整体删除、不留过渡路径。
- [诗人候选级先验计划](<plans/2026-11-05-bard-candidate-prior-plan.md>) — 同父成对标签（生产搜索续跑）→ 线性「动作 × 状态特征」打分器 → 只覆盖 oGCD 首步；32 seed +0.95 %、留出 64 seed +0.69 %，已进生产；GCD 覆盖整条被否决（−16.76 %）。
- [诗人价值模型返工计划](<plans/2026-11-03-bard-value-model-rework.md>) — S1–S6 六步（换 ledger / 搜索加速与兄弟支配裁剪 / 整段轨迹 / 同父兄弟对训练目标 / 时间轴阶段图含血量轴 / 重跑认证），回答"离线指标一直涨、端到端一直不涨"；排在 W4b 之后、W5 之前。
- [诗人 Top20 状态表](<plans/2026-11-01-bard-status.md>) — 阶段、门禁、保真、性能、数据、缺口六块的最新实测读数与出处；W0 明细在 `artifacts/reports/w0/`。

## 归档（非现行）

历史计划、实验记录与废弃契约保留决策与读数出处，**不作为现行依据**；现行参考见 [ai-acr/README.md](ai-acr/README.md)，负结果索引见 [ai-acr/negative-results.md](ai-acr/negative-results.md)。

- [2026-11-01-bard-gates-review.md](archive/plans/2026-11-01-bard-gates-review.md) — 诗人 Top20 门禁复核：拟议变更清单（归档）。
- [2026-10-30-bard-top20-unblock.md](archive/plans/2026-10-30-bard-top20-unblock.md) — 诗人 Top20 解阻任务卡：机制纠错与实测阶段记录（归档）。
- [2026-10-30-bard-top20-refactor-review.md](archive/plans/2026-10-30-bard-top20-refactor-review.md) — 诗人 Top20 审查与执行补充：原审查与阶段记录（归档）。
- [2026-10-26-model-based-combat-planner.md](archive/plans/2026-10-26-model-based-combat-planner.md) — 跨职业模型驱动战斗规划器重建计划：前序设计与阶段记录（归档）。
- [2026-10-25-bard-ai-rebuild-program.md](archive/plans/2026-10-25-bard-ai-rebuild-program.md) — 评估面 → 事实层 → 环境层 → D0 天花板测量 → 训练与价值 → 版本升级演练。**2026-10-26 关闭**：A–C 与 D0/D1/D2/D6 交付；价格（D3）与续期价值（D4）两轮负结果，D5/X4/X5 按中止条款不做。
- [2026-10-23-window-order-and-dot-timing.md](archive/plans/2026-10-23-window-order-and-dot-timing.md)
- [2026-10-23-buff-coverage-and-distillation.md](archive/plans/2026-10-23-buff-coverage-and-distillation.md)
- [2026-10-24-window-aware-policy-proposal.md](archive/plans/2026-10-24-window-aware-policy-proposal.md)
- [2026-10-24-dot-snapshot-and-three-intents.md](archive/plans/2026-10-24-dot-snapshot-and-three-intents.md)
- [2026-10-24-model-first-refactor.md](archive/plans/2026-10-24-model-first-refactor.md)
- [2026-10-24-timeline-aware-planner.md](archive/plans/2026-10-24-timeline-aware-planner.md)
- [2026-10-25-bard-detail-tuning.md](archive/plans/2026-10-25-bard-detail-tuning.md)
- [2026-10-25-bard-ai-refactor-and-learning.md](archive/plans/2026-10-25-bard-ai-refactor-and-learning.md) — A/B 阶段与 T1–T7 的执行记录与读数出处。
- [2026-10-26-bard-ai-structure-and-leftovers.md](archive/plans/2026-10-26-bard-ai-structure-and-leftovers.md) — BardAI 结构与遗留项收敛：结构审计、`Experimental` 隔离补全、死件清理、目录落地、训练器 T0、W10 训练与契约（S1–S8）。

### 归档契约（非现行）

- [brd-prices-v1.md](archive/contracts/brd-prices-v1.md) — 影子价格 JSON：五个系数、NNLS 拟合、`tableHash` / `pricesHash`。**D3 已中止、代码已删（R4.3）**，本文仅存历史契约。
- [brd-utility-v1.md](archive/contracts/brd-utility-v1.md) — D4 续期价值：44 个特征与出处、`utility.json` / `Utility.g.cs`、`utilityHash`、拟合值迭代与装载校验。**D4 已中止、代码已删（R4.3）**，本文仅存历史契约。

## 契约

- [contracts/](contracts/) — 跨层机读契约：
  - [planner-v1.md](contracts/planner-v1.md) — 模型驱动规划器：时间与时钟、状态与置信度、动作与等待、转移与事件、约束与义务、三态结果、收益与标签、样本与产物、随机信息边界、固定团队模板。
  - [planner-acceptance-v1.md](contracts/planner-acceptance-v1.md) — 规划器验收：必过门、数据拆分、门槛冻结流程（数值全部 `未冻结`）、案例集与未测项。
  - [objective-v2.md](contracts/objective-v2.md) — 训练目标函数与计分口径。
  - [mechanics.md](contracts/mechanics.md) — 机制 profile 的 JSON schema、`tableHash` 算法、部署门。
  - [trajectory-v1.md](contracts/trajectory-v1.md) — episode JSONL 字段、seed/split 分区、配对 bootstrap。
  - [observation-v1.md](contracts/observation-v1.md) — 观察层的在途/新鲜度投影。
  - [brd-projection-v1.md](contracts/brd-projection-v1.md) — 观测 → `PlannerState` 的投影：`EmptyUnknown` 起点、三条已知性载体、五列字段矩阵（来源/单位/已知性/失效/消费者）、`PlanningHorizonEnd` 与 `CombatEnd` 分离。
  - [brd-kpi-v1.md](contracts/brd-kpi-v1.md) — 五原则 KPI 的机读契约：指标 id、公式、分母、采样时机与未测写法。
  - [brd-thresholds-v1.md](contracts/brd-thresholds-v1.md) — 相对门槛 JSON：`R`、样本下限、判定粒度、bootstrap 与刷新流程。
  - [brd-facts-v1.md](contracts/brd-facts-v1.md) — 职业事实 JSON：动作 / 状态 / 量谱字段、`factsHash` 与 `BardJobFacts` / `SimulatedActionSpec` 的对账。
  - [brd-fidelity-v1.md](contracts/brd-fidelity-v1.md) — B6 事件级保真度：报告 schema、cast / DoT 窗口 / buff / damage 口径、阈值重定规则与首轮读数。
  - [fight-schedule.md](contracts/fight-schedule.md) — boss 轴 JSON 格式与边界规则。
  - [brd-axes-v1.md](contracts/brd-axes-v1.md) — 机器共识轴：逐秒可选中/目标数/停手投票、窗口合并、与人工轴 ±1000 ms 对比门、单 parse 草稿差异分类。
  - [brd-party-buffs-v1.md](contracts/brd-party-buffs-v1.md) — 队友 buff 相位（只读证据）：`applybuff`/`refreshbuff`/`removebuff` 的 source 分类、首次挂载与时长分布、逐秒覆盖、`n >= 10`；训练侧消费已于 2026-10-26 撤销（统一固定窗，见负结果 §18）。
  - [brd-decisions-v1.md](contracts/brd-decisions-v1.md) — 决策点数据集：`(状态, 候选集, 人类选择)`、例外分类、`partitionOk` / `worldAgrees` 对账、分层一致率与后悔分桶。
  - [brd-ceiling-v1.md](contracts/brd-ceiling-v1.md) — D0 一步改进：顺序贪心与逐帧优势上界的区分、120 秒折算、门与空值自检。
  - [brd-structure-v1.md](contracts/brd-structure-v1.md) — D6 结构参数坐标搜索：四个整数、写死网格、配对下界 / 噪声线 / 留出轴 / 墙钟的门算术与 `eval structure`。
  - [brd-top20-manifest-v1.md](contracts/brd-top20-manifest-v1.md) — R0 冻结清单：60 份 dev parse 的身份、逐份已知性（属性 / 装备 / 武器伤害 / 食物 / 队友 buff / 药水）、SHA256、报告级分组、按 report 的划分与 13 条门；`data audit` 的离线只读产物。
  - [brd-top20-score-v1.md](contracts/brd-top20-score-v1.md) — R0 计分尺子：等权 ratio of means、按 report 聚类的配对 bootstrap、单侧 5 % 分位下界与两侧精度区间、未取整阈值比较、模型误差证书下的保守下界、Holm 多重校正、按方向的 KPI 界与四种主张等级；`data score` 的离线只读产物。
  - [brd-top20-boundary-v1.md](contracts/brd-top20-boundary-v1.md) — R0 任务边界：共享源码的 owner 矩阵、跨程序集公开面暴露的链接类型、逐符号删除清单（保留 / 改造 / 删除 / 仅测试）、必测项的证据来源与负责阶段、未决决策表；`Top20BoundaryTests` 逐表钉住。

## 规范与图

- `conventions/` — 维护规范：[documentation.md](conventions/documentation.md)、[comments-and-i18n.md](conventions/comments-and-i18n.md)、[diagrams-and-guides.md](conventions/diagrams-and-guides.md)。
- `diagrams/` — 三张架构图的 Mermaid 图源与 SVG 产物：
  - [framework-architecture.mmd](diagrams/framework-architecture.mmd) / [.svg](diagrams/framework-architecture.svg)
  - [combat-routine-frame.mmd](diagrams/combat-routine-frame.mmd) / [.svg](diagrams/combat-routine-frame.svg)
  - [acr-architecture.mmd](diagrams/acr-architecture.mmd) / [.svg](diagrams/acr-architecture.svg)

## 外部资料

- [ffxiv-cn-terminology-sources.md](ffxiv-cn-terminology-sources.md) — 国服译名的核对方法。
- [ffxiv-pve-combat-timing.md](ffxiv-pve-combat-timing.md) — GCD/oGCD/读条、animation lock、输入队列、客户端-服务器、snapshot/application、3 秒周期；带证据分级与来源。
- [ffxiv-brd-pve.md](ffxiv-brd-pve.md) — 诗人技能表、三首歌与 Repertoire 判定点、双 DoT/Iron Jaws、两分钟爆发与 Coda；数值带版本边界。
- [ffxiv-mechanics-crosscheck.md](ffxiv-mechanics-crosscheck.md) — 官方 Job Guide、xivanalysis 与本仓的逐条数值对照。

## 已知的目录 / 命名空间错位

这四处是当前结构，不是疏漏；改名会引发全仓连锁改动，因此保持现状。

1. **`Modules/` 在命名空间里被丢弃**：`Modules/CombatRoutine` → `AEAssist4.CombatRoutine`，`Modules/Home` → `AEAssist4.Home`。按命名空间反查目录会失效。
2. **`Contracts` 的命名空间字面上嵌在 Core 模块命名空间之下**：`AEAssist4.CombatRoutine.Contracts` 看起来像 Core 模块的子命名空间，但它是独立 ABI 程序集，不引用 Core。
3. **`ActionKind` 在两个命名空间各有一份**：`Contracts.ActionKind`（Gcd/Ogcd/Item/Potion/Virtual）与 `Framework.MemApi.ActionKind`（Action/Item/Potion）。同时引用两边时要加别名区分。
4. **`Framework/MemApiInterface/` 与 `Framework/MemApi/` 共用命名空间** `AEAssist4.Framework.MemApi`。因此“业务代码只依赖接口层”无法用 `using` 判断，只能看实际引用的类型名。

