# AEAssist4 文档索引

| 内容 | 位置 |
|---|---|
| 系统在某种输入下应当怎么表现（WHEN/THEN） | `openspec/specs/<capability>/spec.md` |
| 系统由什么组成、谁依赖谁、一帧里谁先谁后 | `docs/architecture.md` |
| 某个目录里有什么、改时的本地约定 | 该目录或最近祖先的 `AGENTS.md` |
| 跨领域现行参考（发布基线、格式、性能、术语、外部研究） | 本目录 |
| 仓库维护规范（文档、注释与 i18n、图） | `docs/conventions/` |
| 已排除方向与负结果 | `docs/ai-acr/negative-results.md` |

`docs/` 只放现行参考，不设归档目录；已完成计划、历史快照与过程记录不保留，只把仍然有效的结论并入对应的现行文档。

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
| `src/AEAssist4.CombatRoutine.Ai/` | [AGENTS.md](../src/AEAssist4.CombatRoutine.Ai/AGENTS.md) |
| `src/AEAssist4.ImGuiEx/` | [AGENTS.md](../src/AEAssist4.ImGuiEx/AGENTS.md) |
| `src/AEAssist4.Analyzers/` | [AGENTS.md](../src/AEAssist4.Analyzers/AGENTS.md) |
| `src/AEAssist4.BardAI.Codegen/` | [AGENTS.md](../src/AEAssist4.BardAI.Codegen/AGENTS.md) |
| `src/AEAssist4.Loader/` | [AGENTS.md](../src/AEAssist4.Loader/AGENTS.md) |
| `src/AEAssist.ACR.BardAI/` | [AGENTS.md](../src/AEAssist.ACR.BardAI/AGENTS.md) |
| `src/AEAssist.ACR.MachinistAI/` | [AGENTS.md](../src/AEAssist.ACR.MachinistAI/AGENTS.md) |
| `test/AEAssist4.Simulation/` | [AGENTS.md](../test/AEAssist4.Simulation/AGENTS.md) |
| `test/AEAssist4.Simulator/` | [AGENTS.md](../test/AEAssist4.Simulator/AGENTS.md) |
| `test/AEAssist4.CombatRoutine.Tests/` | [AGENTS.md](../test/AEAssist4.CombatRoutine.Tests/AGENTS.md) |
| `test/AEAssist4.CombatRoutine.Fidelity/` | [AGENTS.md](../test/AEAssist4.CombatRoutine.Fidelity/AGENTS.md) |
| `tools/AEAssist4.CombatRoutine.DataPipeline/` | [AGENTS.md](../tools/AEAssist4.CombatRoutine.DataPipeline/AGENTS.md) |
| `tools/AEAssist4.CombatRoutine.Training/` | [AGENTS.md](../tools/AEAssist4.CombatRoutine.Training/AGENTS.md) |
| `tools/AEAssist4.BardAI.Trainer/` | [AGENTS.md](../tools/AEAssist4.BardAI.Trainer/AGENTS.md) |
| `tools/AEAssist4.Timeline.Validator/` | [AGENTS.md](../tools/AEAssist4.Timeline.Validator/AGENTS.md) |

## 现行参考

- [ai-acr/README.md](ai-acr/README.md) — AI 诗人 ACR 的索引：范围、判据归属、估值、调参、目标/时间轴、恢复、验证、性能、负结果、开发流程与效果评估（单一职责文档集）。
- [architecture.md](architecture.md) — 三条接入路径、DI 组合根、每帧管线、游戏数据访问层。
- [target-selector.md](target-selector.md) — 自动选敌设置、候选来源与副本规则接入。
- [combat-routine-release-baseline.md](combat-routine-release-baseline.md) — 发布门禁命令与 CI、ACR 支持范围。
- [combat-routine-timeline-format.md](combat-routine-timeline-format.md) — 外部时间轴 JSON 格式。
- [combat-routine-performance.md](combat-routine-performance.md) — 性能基线与复现路径。
- [combat-routine-capacity-and-overflow.md](combat-routine-capacity-and-overflow.md) — 固定容量 profile 表。
- [combat-routine-package-authoring.md](combat-routine-package-authoring.md) — ACR 作者参考。
- [ai-acr/machinist-baseline.md](ai-acr/machinist-baseline.md) — 机工士单体循环与模拟验收。
- [combat-routine-simulator-fixtures.md](combat-routine-simulator-fixtures.md) — 模拟器的 Bard 场景与替身降级形态。
- [simulation-add-a-job.md](simulation-add-a-job.md) — 在模拟世界里新增职业的步骤。
- [world-probe.md](world-probe.md) — 真机世界探针：`WORLD` 日志字段、采集流程与逐字段对照。
- [field-testing.md](field-testing.md) — 真机木桩测试：装前检查、调试接口自检脚本、开测前清单与测后读数顺序。

## 契约

- [contracts/](contracts/) — 跨层机读契约：
  - [planner-v1.md](contracts/planner-v1.md) — 模型驱动规划器：时间与时钟、状态与置信度、动作与等待、转移与事件、约束与义务、三态结果、收益与标签、样本与产物、随机信息边界、固定团队模板。
  - [objective-v2.md](contracts/objective-v2.md) — 训练目标函数与计分口径。
  - [mechanics.md](contracts/mechanics.md) — 机制 profile 的 JSON schema、`tableHash` 算法、部署门。
  - [trajectory-v1.md](contracts/trajectory-v1.md) — episode JSONL 字段、seed/split 分区、配对 bootstrap。
  - [observation-v1.md](contracts/observation-v1.md) — 观察层的在途/新鲜度投影。
  - [brd-projection-v1.md](contracts/brd-projection-v1.md) — 观测 → `PlannerState` 的投影：`EmptyUnknown` 起点、三条已知性载体、五列字段矩阵（来源/单位/已知性/失效/消费者）、`PlanningHorizonEnd` 与 `CombatEnd` 分离。
  - [brd-kpi-v1.md](contracts/brd-kpi-v1.md) — 五原则 KPI 的机读契约（正文为 v2，按有效分钟归一）：指标 id、公式、分母、采样时机与未测写法。
  - [brd-thresholds-v1.md](contracts/brd-thresholds-v1.md) — 相对门槛 JSON：`R`、样本下限、判定粒度、bootstrap 与刷新流程。
  - [brd-facts-v1.md](contracts/brd-facts-v1.md) — 职业事实 JSON：动作 / 状态 / 量谱字段、`factsHash` 与 `BardJobFacts` / `SimulatedActionSpec` 的对账。
  - [brd-fidelity-v1.md](contracts/brd-fidelity-v1.md) — 事件级保真度：报告 schema、cast / DoT 窗口 / buff / damage 口径、阈值重定规则与首轮读数。
  - [fight-schedule.md](contracts/fight-schedule.md) — boss 轴 JSON 格式与边界规则。
  - [brd-axes-v1.md](contracts/brd-axes-v1.md) — 机器共识轴：逐秒可选中/目标数/停手投票、窗口合并、与人工轴 ±1000 ms 对比门、单 parse 草稿差异分类。
  - [brd-party-buffs-v1.md](contracts/brd-party-buffs-v1.md) — 队友 buff 相位（只读证据）：`applybuff`/`refreshbuff`/`removebuff` 的 source 分类、首次挂载与时长分布、逐秒覆盖、`n >= 10`；训练侧统一使用固定窗（依据见负结果 §18）。
  - [brd-top20-manifest-v1.md](contracts/brd-top20-manifest-v1.md) — 冻结清单：60 份 dev parse 的身份、逐份已知性（属性 / 装备 / 武器伤害 / 食物 / 队友 buff / 药水）、SHA256、报告级分组、按 report 的划分与 13 条门；`data audit` 的离线只读产物。
  - [brd-top20-score-v1.md](contracts/brd-top20-score-v1.md) — 计分尺子：等权 ratio of means、按 report 聚类的配对 bootstrap、单侧 5 % 分位下界与两侧精度区间、未取整阈值比较、模型误差证书下的保守下界、Holm 多重校正、按方向的 KPI 界与四种主张等级；`data score` 的离线只读产物。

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


