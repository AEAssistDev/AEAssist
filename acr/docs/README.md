# ACR 文档索引

ACR 半边（`acr/`）的现行参考。宿主文档在仓库根的 `docs/README.md`。

| 你要做的事 | 先读 |
|---|---|
| 判 AI 诗人这一版打得好不好 | `ai-acr/evaluation.md` |
| 改一帧决策、加一条判据 | `ai-acr/decision-path.md` |
| 查伤害 / DoT / 歌 / 开窗怎么算 | `ai-acr/valuation.md` |
| 调策略数据、跑训练 | `ai-acr/tuning.md`、`ai-acr/policy-values.md` |
| 跑训练 / 保真 / KPI 门禁 | `combat-routine-release-baseline.md` |
| 查机工士基线 | `ai-acr/machinist-baseline.md` |
| 查诗人契约（KPI、门槛、投影、轴、buff、清单、计分） | `contracts/brd-*.md` |
| 查训练目标、轨迹、观察契约 | `contracts/objective-v2.md`、`contracts/trajectory-v1.md`、`contracts/observation-v1.md` |
| 查诗人技能表与机制交叉核对 | `ffxiv-brd-pve.md`、`ffxiv-mechanics-crosscheck.md` |
| 查性能基线与复现 | `combat-routine-performance.md` |
| 查行为契约（WHEN/THEN） | `../openspec/specs/combat-routine-ai-bard/`、`../openspec/specs/combat-routine-bard-parity/` |

## AI 诗人

`ai-acr/README.md` 是那条线的索引：范围、判据归属、估值、调参、目标/时间轴、恢复、验证、性能、负结果、开发流程与效果评估。`ai-acr/negative-results.md` 收录已排除方向与负结果。

## 契约

`contracts/` 是 ACR 侧机读契约：训练目标（`objective-v2`）、轨迹（`trajectory-v1`）、观察（`observation-v1`），以及诗人专属的 `brd-axes-v1`、`brd-fidelity-v1`、`brd-kpi-v1`、`brd-party-buffs-v1`、`brd-projection-v1`、`brd-thresholds-v1`、`brd-top20-manifest-v1`、`brd-top20-score-v1`。

与宿主共用的契约（`planner-v1`、`mechanics`、`fight-schedule`、`brd-facts-v1`）在宿主文档 `../../docs/contracts/`；其中 `brd-facts-v1` 描述的职业事实由宿主的 `AEAssist4.CombatRoutine.JobFacts` 承载，ACR 用 `ProjectReference` 引用（抽仓后才是 DLL，`Private=false`）。

## 外部资料与图

- `ffxiv-brd-pve.md` — 诗人技能表、三首歌与 Repertoire 判定点、双 DoT / Iron Jaws、两分钟爆发与 Coda。
- `ffxiv-mechanics-crosscheck.md` — 官方 Job Guide、xivanalysis 与本仓的逐条数值对照。
- `diagrams/acr-architecture.mmd` / `.svg` — ACR 架构图（图源是唯一出处，改后按宿主 `docs/conventions/diagrams-and-guides.md` 重新渲染）。

## 规范

文档写法、注释与 i18n、图的规则沿用宿主仓的 `docs/conventions/`；本半边不另立一套。
