# ACR 文档索引

ACR 半边（`acr/`）的现行参考。宿主文档在仓库根的 `docs/README.md`。

| 你要做的事 | 先读 |
|---|---|
| 判 AI 诗人这一版打得好不好 | `ai-acr/evaluation.md` |
| 改一帧决策、加一条判据 | `ai-acr/decision-path.md` |
| 查伤害 / DoT / 歌 / 开窗怎么算 | `ai-acr/valuation.md` |
| 调策略数据、跑训练 | `ai-acr/tuning.md`、`ai-acr/policy-values.md` |
| 让系统自己发现策略、把实测差距变成搜索项 | `ai-acr/strategy-discovery.md` |
| 死亡 / 复活后怎么摆 | `ai-acr/recovery.md` |
| 跑训练 / 保真 / KPI 门禁 | `combat-routine-release-baseline.md` |
| 查机工士基线 | `ai-acr/machinist-baseline.md` |
| 查诗人契约（KPI、门槛、投影、轴、buff、清单、计分） | `contracts/brd-*.md` |
| 查训练目标、轨迹、观察契约 | `contracts/objective-v3.md`、`contracts/trajectory-v1.md`、`contracts/observation-v1.md` |
| 查诗人技能表与机制交叉核对 | `ffxiv-brd-pve.md`、`ffxiv-mechanics-crosscheck.md` |
| 加一个职业包、查职业包 ABI | `../../docs/simulation-add-a-job.md`、`../../docs/contracts/job-pack-v1.md` |
| 查职业事实的 JSON 与哈希 | `contracts/brd-facts-v1.md`（导出 `tools/AEAssist4.BardAI.Trainer` 的 `facts-export`，生成 `tools/AEAssist4.JobFacts.Codegen`） |
| 查性能基线与复现 | `combat-routine-performance.md` |
| 查行为契约（WHEN/THEN） | `../openspec/specs/combat-routine-ai-bard/`、`../openspec/specs/combat-routine-bard-parity/` |

## AI 诗人

`ai-acr/README.md` 是那条线的索引：范围、判据归属、估值、调参、目标/时间轴、恢复、验证、性能、负结果、开发流程与效果评估。`ai-acr/negative-results.md` 收录已排除方向与负结果。

## 契约

`contracts/` 是 ACR 侧机读契约：职业事实（`brd-facts-v1`）、训练目标（`objective-v3`，历史见 `objective-v2`）、轨迹（`trajectory-v1`）、观察（`observation-v1`），以及诗人专属的 `brd-axes-v1`、`brd-fidelity-v1`、`brd-kpi-v1`、`brd-party-buffs-v1`、`brd-projection-v1`、`brd-thresholds-v1`、`brd-top20-manifest-v1`、`brd-top20-score-v1`。

目标函数从原始威力换成加权威力（`weighted-potency-objective`）的那次换代的提案、设计与任务账在 `../openspec/changes/archive/2026-11-22-weighted-potency-objective/`；现行公式只以 `contracts/objective-v3.md` 为准。

与宿主共用的契约（`planner-v1`、`mechanics`、`fight-schedule`、`job-pack-v1`）在宿主文档 `../../docs/contracts/`。`brd-facts-v1` 在这里，因为它描述的事实住在两个职业包里（`src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs` 与 `src/AEAssist4.JobPack.Machinist/MachinistJobFacts.cs`），不再有宿主的 `JobFacts` 工程。

## 外部资料与图

- `ffxiv-brd-pve.md` — 诗人技能表、三首歌与 Repertoire 判定点、双 DoT / Iron Jaws、两分钟爆发与 Coda。
- `ffxiv-mechanics-crosscheck.md` — 官方 Job Guide、xivanalysis 与本仓的逐条数值对照。
- `diagrams/acr-architecture.mmd` / `.svg` — ACR 架构图（图源是唯一出处，改后按宿主 `docs/conventions/diagrams-and-guides.md` 重新渲染）。

## 规范

文档写法、注释与 i18n、图的规则沿用宿主仓的 `docs/conventions/`；本半边不另立一套。
