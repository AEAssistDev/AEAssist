# 队友 Buff 相位契约（brd-party-buffs-v1）

`data buffs` 从参考集 FFLogs v2 缓存提取队友 buff 与诗人自身 buff 的起始相位、持续时长与逐秒覆盖分布，产出只读证据报告（单场 `brd-party-buffs-v1`、汇总 `brd-party-buffs-summary-v1`）。实现位于 `acr/tools/AEAssist4.CombatRoutine.DataPipeline/Buffs/`。

报告仅作只读分析证据，不写 `Schedules/*.json`，不参与世界或训练侧相位配置（世界统一使用 `SimulatedPartySpec.Default`）。

## CLI 与退出码

```powershell
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data buffs `
  --generated-on=YYYY-MM-DD --out=artifacts/reports/party-buffs
```

| 选项 | 默认值 | 说明 |
|---|---|---|
| `--set` | 全部三集 | `reference` / `reference-101` / `reference-102`（逗号分隔） |
| `--fight` | 按集映射 | `reference→lindwurm`、`reference-101→m1s`、`reference-102→m2s`；显式指定时限单集且须匹配默认映射 |
| `--generated-on` | 必填 | `YYYY-MM-DD`（不读取系统时钟） |
| `--out` | `artifacts/reports/party-buffs` | 写出 `<fight>.json` 与 `summary.json` |
| `--corpus` | `artifacts/fflogs` | v2 缓存根目录 |

退出码：`0` = 成功；`2` = 参数、语料或缓存错误。

## 分类规则（`PartyBuffsClassifier`）

序列与缓存绑定及身份校验（命中率 ≥ 99%）复用 `BardAxesCorpus`。仅处理目标为诗人（`targetID == bardActorId`）的 `applybuff` / `refreshbuff` / `removebuff`（`ownBuffs[]` 含诗人施放给自身或队伍成员的事件）：

| 分区 | 条件 |
|---|---|
| `teammateBuffs[]` | `sourceID != bardActorId`，源存在于 `actors.json`，`subType` 为玩家职业/基础职业且与诗人不同名 |
| `ownBuffs[]` | `sourceID == bardActorId`，目标为诗人或队伍成员 |
| `unknownSources[]` | 其余全部，不并入 `teammateBuffs[]` |

`unknownSources[].reason` 枚举：`not-in-actors`、`missing-source`、`actor-subtype-unknown`、`pet-source-owner-unknown`、`non-party-subtype`、`same-name-as-bard`。

`partyWide` 为启发式标志：teammate 为同一 `(source, status)` 在挂到诗人前后 3 秒内亦挂给其他队友；own 为该状态至少一次目标非诗人自身。

## Application、Run、分布与覆盖

- **Run 规则**：首次 `applybuff`/`refreshbuff` 开启 run；`refreshbuff` 续期不重开；run 已开启时遇到 `applybuff` 先于当前时刻收口旧 run 再开新 run；`removebuff` 收口；战斗结束未收口按 `fightEnd − start` 计并记入 `missingRemove`；无前驱 application 的 `removebuff` 忽略。
- **Own 施放簇**：`ownBuffs[]` 的逐目标事件按 5 秒间隔折叠为施放簇，`applications` / `firstStarts` / `allStarts` 均以簇计。
- **分布（`PartyBuffDistribution`）**：`{ n, min, p10, p25, p50, p75, p90, max }`（`durations` 另含 `missingRemove`）。分位采用 **nearest-rank**（`rank = ceil(percent / 100 * n)`），`n = 0` 时统计量全为 `null`。
  - `firstStarts`：每份 parse 最多 1 个样本；`n < 10`（`minSamples = 10`）时打标 `sampleWarning = "below-min-samples"` 并写入 `warnings[]` 与 `summary.json` 的 `belowMinSamples[]`，不删除数据。
  - `allStarts`：全部 application（own 为全部簇起点）。
  - `durations`：全部收口 run 时长。
- **逐秒覆盖（`overlap`）**：`{ resolutionMs: 1000, counts[] }`，`counts[s]` 为 `[s*1000, (s+1)*1000)` 内存在激活 run 的 parse 份数；数组长度等于集内最长战斗秒数。`ownBuffs[]` 按同场全目标 run 并集计算。

## 报告结构

- **单场报告（`brd-party-buffs-v1`）**：`schema`、`fight`、`set`、`generatedOn`、`minSamples`、`parses{ n, ids[], sources[] }`、`method{ target, classification, starts, durations, overlap, quantile, minSamples }`、`teammateBuffs[]`、`ownBuffs[]`、`unknownSources[]`、`warnings[]`。
  - 状态行字段：`statusId`、`name`、`section`、`partyWide`、`sources[]`、`targets[]`（按 `subType` 聚合，附升序 `actorIds`）、`applications`、`parses`、`firstStarts`、`allStarts`、`durations`、`overlap`、`perParse[]`（含 `firstApplyRefresh`）、`sampleWarning`。
- **汇总报告（`brd-party-buffs-summary-v1`）**：`schema`、`generatedOn`、`sets[{ set, fight, parses, teammateStatuses, ownStatuses, unknownSources, teammateApplications, ownApplications, belowMinSamples[] }]`。

## 不变量

1. 只读缓存，不引用 Simulation / BardAI / Core。
2. 跨 parse 聚合以 `(subType)` 而不是裸 `actorId` 为键；路径字段一律使用相对语料根的正斜杠路径。
3. 事件按 `(timestamp, 文件内序)` 稳定排序，所有输出列表按固定键排序，不读挂钟与随机数，相同输入两次运行逐字节一致。
