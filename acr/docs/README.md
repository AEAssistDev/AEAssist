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
| 查战士基线 | `ai-acr/warrior-baseline.md` |
| 查诗人契约（KPI、门槛、投影、轴、buff、清单、计分） | `contracts/brd-*.md` |
| 查训练目标、轨迹、观察契约 | `contracts/objective-v4.md`、`contracts/trajectory-v1.md`、`contracts/observation-v1.md` |
| 查诗人技能表与机制交叉核对 | `ffxiv-brd-pve.md`、`ffxiv-mechanics-crosscheck.md` |
| 加一个职业包、查职业包 ABI | `../../docs/simulation-add-a-job.md`、`../../docs/contracts/job-pack-v1.md` |
| 查职业事实的 JSON 与哈希 | `contracts/brd-facts-v1.md`（导出用 `../tools/AEAssist4.BardAI.Trainer` 的 `facts-export`，生成用 `../tools/AEAssist4.JobFacts.Codegen`） |
| 查性能基线与复现 | `combat-routine-performance.md` |
| 查行为契约（WHEN/THEN） | `../openspec/specs/combat-routine-ai-bard/`、`../openspec/specs/combat-routine-bard-parity/`、`../openspec/specs/job-pack-content/` |

## AI 诗人

`ai-acr/README.md` 是那条线的索引：范围、判据归属、估值、调参、目标/时间轴、恢复、验证、性能、负结果、开发流程与效果评估。`ai-acr/negative-results.md` 收录已排除方向与负结果。

## 契约

`contracts/` 是 ACR 侧机读契约：职业事实（`brd-facts-v1`）、训练目标（`objective-v4`；`objective-v3` / `objective-v2` 是上一代契约，读数与基线不可与 v4 互比）、轨迹（`trajectory-v1`）、观察（`observation-v1`），以及诗人专属的 `brd-axes-v1`、`brd-fidelity-v1`、`brd-kpi-v1`、`brd-party-buffs-v1`、`brd-projection-v1`、`brd-thresholds-v1`、`brd-top20-manifest-v1`、`brd-top20-score-v1`。

现行目标函数只以 `contracts/objective-v4.md` 为准。

与宿主共用的契约（`planner-v1`、`mechanics`、`fight-schedule`、`job-pack-v1`）在宿主文档 `../../docs/contracts/`。`brd-facts-v1` 在这里，因为它描述的事实住在两个职业包里（`src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs` 与 `src/AEAssist4.JobPack.Machinist/MachinistJobFacts.cs`）。

## 外部资料与图

- `ffxiv-brd-pve.md` — 诗人技能表、三首歌与 Repertoire 判定点、双 DoT / Iron Jaws、两分钟爆发与 Coda。
- `ffxiv-mechanics-crosscheck.md` — 官方 Job Guide、xivanalysis 与本仓的逐条数值对照。
- `diagrams/acr-architecture.mmd` / `.svg` — ACR 架构图（图源是唯一出处，改后按宿主 `docs/conventions/diagrams-and-guides.md` 重新渲染）。

## 规范

文档写法、注释与 i18n、图的规则沿用宿主仓的 `docs/conventions/`；本半边不另立一套。

### 攻击目标准入

- 所有 ACR 都复用宿主的 [TargetSelection](../../src/AEAssist4.CombatRoutine.Contracts/CombatFrame/TargetSelection.cs)。用 `Admit` 检查指定目标，用 `Collect` 收集候选。存活、可选中、视线阻挡冷却、敌对列表和倒计时等通用准入规则由宿主契约统一处理。职业策略不要重复实现这些检查，也不要用 `IsHostile` 再次否决宿主已准入的当前目标。
- 当前目标缺少敌对标志时，读取 [ActionStateSnapshot.NativeAcceptedTargetObjectId](../../src/AEAssist4.CombatRoutine.Contracts/CombatFrame/ActionState.cs)，逐个确认候选技能接受同一个目标 ID。查询具体技能的射程和视线时，使用 [ICombatFrame.IsActionTargetReachable](../../src/AEAssist4.CombatRoutine.Contracts/CombatFrame/ICombatFrame.cs)。
- 通用准入规则需要调整时，在宿主契约中统一修正。职业策略在准入结果之上决定技能优先级、目标优先级和 AoE 收益。
