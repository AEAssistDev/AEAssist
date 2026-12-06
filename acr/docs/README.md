# ACR 文档索引

ACR 半边（`acr/`）的现行文档索引。宿主文档索引在 `../../docs/README.md`。

## 快速导航

| 主题 | 文档 |
|---|---|
| 诗人 AI 总览、判定与开发流程 | `ai-acr/README.md`、`ai-acr/overview.md`、`ai-acr/workflow.md` |
| 诗人决策链路、判据归属与不变量 | `ai-acr/decision-path.md` |
| 诗人估值公式（直伤 / DoT / 战歌 / 灵魂之声） | `ai-acr/valuation.md` |
| 诗人策略排班面、标量容差与调参口径 | `ai-acr/policy-values.md`、`ai-acr/tuning.md` |
| 诗人效果评估、五原则 KPI 与门槛 | `ai-acr/evaluation.md` |
| 诗人自主搜索与策略发现 | `ai-acr/search.md`、`ai-acr/strategy-discovery.md` |
| 诗人目标模型、时间轴消费与死亡恢复 | `ai-acr/targets-and-timeline.md`、`ai-acr/recovery.md` |
| 诗人验证命令、性能账与硬边界清单 | `ai-acr/verification.md`、`ai-acr/performance.md`、`ai-acr/negative-results.md` |
| 机工士 PvE 基线 | `ai-acr/machinist-baseline.md` |
| 战士 PvE 循环 | `ai-acr/warrior-baseline.md` |
| 白魔法师 PvE 基线 | `ai-acr/white-mage-baseline.md` |
| ACR 发布门禁与性能基准 | `combat-routine-release-baseline.md`、`combat-routine-performance.md` |
| 诗人技能表与世界机制外部核对 | `ffxiv-brd-pve.md`、`ffxiv-mechanics-crosscheck.md` |
| ACR 侧机读契约（目标 / 轨迹 / 观察 / 诗人契约） | `contracts/objective-v4.md`、`contracts/trajectory-v1.md`、`contracts/observation-v1.md`、`contracts/brd-*.md` |
| 职业包 ABI 与新增职业指南（宿主文档） | `../../docs/contracts/job-pack-v1.md`、`../../docs/simulation-add-a-job.md` |
| 行为契约（WHEN/THEN） | `../openspec/specs/combat-routine-ai-bard/`、`../openspec/specs/combat-routine-bard-parity/`、`../openspec/specs/job-pack-content/` |

## 契约与架构图

- `contracts/` 存放 ACR 侧机读契约：现行训练目标 `objective-v4.md`、轨迹 `trajectory-v1.md`、观察 `observation-v1.md`，以及诗人专属的 `brd-axes-v1.md`、`brd-facts-v1.md`、`brd-fidelity-v1.md`、`brd-kpi-v1.md`、`brd-party-buffs-v1.md`、`brd-projection-v1.md`、`brd-thresholds-v1.md`、`brd-top20-manifest-v1.md`、`brd-top20-score-v1.md`。
- 与宿主共用的契约（`planner-v1`、`mechanics`、`fight-schedule`、`job-pack-v1`）位于 `../../docs/contracts/`。
- 四个职业包位于 `acr/src/`：`AEAssist4.JobPack.Bard`（`Generated/Facts.g.cs` 由 `AEAssist4.JobFacts.Codegen` 生成）、`AEAssist4.JobPack.Machinist`、`AEAssist4.JobPack.Warrior`、`AEAssist4.JobPack.WhiteMage`，对应四个入口包 `BardAI`、`MachinistAI`、`WarriorAI`、`WhiteMageAI`。
- `diagrams/acr-architecture.mmd` / `diagrams/acr-architecture.svg` 为 ACR 架构图，遵循 `../../docs/conventions/diagrams-and-guides.md`。

## 通用规范

文档写法、注释、i18n 与绘图规则沿用宿主仓 `../../docs/conventions/`。

### 攻击目标准入

- 所有 ACR 复用宿主 [TargetSelection](../../src/AEAssist4.CombatRoutine.Contracts/CombatFrame/TargetSelection.cs)，使用 `Admit` 检查指定目标、`Collect` 收集候选。存活、可选中、视线阻挡冷却、敌对列表与倒计时等通用准入规则由宿主契约统一处理；职业策略不重复实现准入检查，也不以 `IsHostile` 否决宿主已准入的当前目标。
- 当前目标缺少敌对标志时，读取 [ActionStateSnapshot.NativeAcceptedTargetObjectId](../../src/AEAssist4.CombatRoutine.Contracts/CombatFrame/ActionState.cs) 逐技能确认目标匹配；射程与视线查询使用 [ICombatFrame.IsActionTargetReachable](../../src/AEAssist4.CombatRoutine.Contracts/CombatFrame/ICombatFrame.cs)。
- 职业策略在宿主准入结果之上裁决技能优先级、目标优先级与 AoE 收益。
