# Top20 冻结清单契约（brd-top20-manifest v1）

`data audit` 的机读输出契约（`schema = "brd-top20-manifest"`，`version = 1`），记录参考集 parse 的纳入/排除、已知性、逐 parse 环境规格、聚类与划分及门禁判定。实现位于 `acr/tools/AEAssist4.CombatRoutine.DataPipeline/Top20/`。

## CLI 与退出码

```powershell
$h = git rev-parse --short HEAD
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data audit `
  --corpus=artifacts/fflogs --out=artifacts/reports/data/top20-audit.json `
  --generated-on=YYYY-MM-DD --source-commit=$h --source-worktree=clean
```

| 选项 | 说明 |
|---|---|
| `--corpus` | 语料目录（默认 `artifacts/fflogs`） |
| `--out` | 输出路径（默认 `artifacts/reports/data/top20-audit.json`；禁止落在语料目录内） |
| `--generated-on` | 必填 `YYYY-MM-DD`（不读取系统时钟） |
| `--source-commit` | 源码 commit；缺失导致 `source-provenance` 失败 |
| `--source-worktree` | `clean` / `dirty` / `unknown`（默认 `unknown`，为 `unknown` 时 `source-provenance` 失败） |
| `--set` | 逗号分隔或重复指定，允许 `reference` / `reference-101` / `reference-102`（默认全跑） |
| `--schedules` | schedule 声明目录（默认 `test/AEAssist4.Simulation/Schedules`） |

退出码：`0` = 必守门全 PASS；`1` = 存在必守门非 PASS（清单仍落盘）；`2` = 参数、语料或参考序列错误。

## 离线边界

只读 `<corpus>/<group>/<report>/f<fight>/{meta.json,actors.json,events.jsonl}`、`<corpus>/<set>/reference-sequences.jsonl` 与 schedule 声明文件。`boundary` 段固定声明 `networkAccess = "none"`、`credentialsRead = "none"`、`corpusWrites = "none"` 与允许读取的文件白名单；不读 `.token.json`，不写语料目录。

## 顶层字段

| 字段 | 说明 |
|---|---|
| `schema` / `version` | `"brd-top20-manifest"` / `1` |
| `generatedOn` | `--generated-on` 原文 |
| `generator` | `{ assembly, command }` |
| `source` | `{ corpusRoot, sourceCommit, sourceWorktree, files[], cacheDirectories, incompleteCacheDirectories[], unusedCacheKeys[] }` |
| `sets[]` | `{ set, fight, referenceFile, sequencesSeen, rowsIncluded, rowsExcluded, independentReports, encounter, zone, patch }` |
| `rows[]` | 按参考序列 rank 升序排列的纳入行 |
| `exclusions[]` | `{ parseId, set, rank, report, fightId, reason, detail }` |
| `clusters` | `{ reports[], players[], floor{ status, minimumRequired, detail } }` |
| `splits` | `{ rule, modulus, sealedAvailable, assignments[], rowsBySplit[], coverageBySet[], leakage[] }` |
| `gates[]` | `{ id, required, status, detail }` |
| `counts` | `{ sequencesSeen, rowsIncluded, rowsExcluded, reportClusters, playerClusters }` |
| `boundary` | 离线边界声明与读文件白名单 |
| `datasetHash` | 数据集 SHA-256（小写 hex） |

## 行字段（`rows[]`）

| 字段 | 说明 |
|---|---|
| `identity` | `{ parseId, set, fightName, rank, report, fightId, bardActorId, player }`，`parseId = "<set>#<rank:D2>"` |
| `fight` | `{ startTimeMs, durationMs, kill, encounter, zone, patch }` |
| `reportGroup` / `playerGroup` / `playerGroupKnownness` | `report:<reportCode>` / `bard:<player>`（无名时 `bard:actor:<id>`，`unknown`） |
| `split` / `splitBucket` | 按 report 划分的分区与桶号 |
| `cache` | `{ cachePath, identityHitRate, metaEventCount, actualEventCount, eventCountMatches, sourceFiles[], candidates[] }` |
| `environment` | `{ hash, completeness, missing[], worldFacts, policyForecast }`；`worldFacts` 含 9 维证据（`fightStart`/`durationMs`/`bossActorId`/`targetability[]`/`geometry[]`/`partyBuffs[]`/`itemUses[]`/`deaths[]`/`prePullSource`），`policyForecast` 分列 `revealed[]` 与 `withheld[]` |
| `observations[]` | 固定 8 键：`attributes`、`substats`、`main-stat`、`gear`、`weapon-damage`、`food`、`party-buffs`、`potion` |
| `digest` | `{ lines, types[], firstTimestampMs, lastTimestampMs, actorCount, bossActorIds[], bardCastEvents, bardDamageEvents, combatantInfoPresent }` |

`partyBuffs[]` 仅统计目标为诗人的队友 `applybuff` / `refreshbuff` / `removebuff`；`refreshbuff` 延续原窗口起点。

## 已知性规则

`knownness` 取值：`known` / `declared` / `partial` / `unknown`。

- `known`：来自缓存实测证据，必填 `source`。
- `declared`：来自 schedule 或参考序列声明，必填 `source`。
- `partial`：部分证据可得，必填 `source` 与 `reason`。
- `unknown`：禁止用 `0`、`false` 或空集合替代，值字段必须为空且必填 `reason`。

## 排除原因与候选缓存选择

- 候选缓存选择顺序：动作序列身份命中率降序 → `meta.bardActorId` 一致优先 → 相对路径升序。身份命中率为参考序列 `(100ms 桶, ability guid)` 在缓存 cast 中复现比例，阈值 `≥ 0.99`。
- 排除原因：`cache-absent`、`cache-invalid`、`identity-mismatch`（命中率 `< 0.99`）、`event-count-mismatch`（触发 `cache-completeness` 失败）、`duration-missing`（`durationMs ≤ 0`）。

## 聚类与划分

- 划分规则：`bucket = big-endian uint32(SHA256(utf8(reportCode))[0..4]) % 10`；`0–5` 为 `train`、`6–7` 为 `validation`、`8–9` 为 `calibration`，按 `report` 聚类划分，同 report 不跨 split。
- `sealedAvailable` 恒为 `false`。
- `clusters.reports[]` 按 `report:<reportCode>` 聚；`clusters.players[]` 按声明名 `bard:<player>` 聚；`clusters.floor.status` 恒为 `UNTESTED`。

## 门禁清单（10 必守 + 3 非必守）

| `id` | 必守 | PASS 条件 |
|---|---|---|
| `manifest-schema` | 是 | `schema`/`version` 正确且 `generatedOn` 为合法 `YYYY-MM-DD` |
| `cache-completeness` | 是 | 无不完整缓存目录且无 `event-count-mismatch` |
| `sequence-identity` | 是 | 至少 1 行纳入且全部身份命中率 `≥ 0.99` |
| `unknown-never-zero` | 是 | `unknown` 无值且有 `reason`；非 `unknown` 有 `source` |
| `report-clustering` | 是 | 每行 `reportGroup = report:<report>` 且分组数等于独立 report 数 |
| `split-report-disjoint` | 是 | 每 report 唯一 split 且 `leakage` 为空 |
| `frozen-candidate-list` | 是 | 每个集满足 `sequencesSeen = rowsIncluded + rowsExcluded` |
| `declaration-source` | 是 | schedule 可读且 `encounter`/`zone`/`patch` 与 `Top20Declarations` 一致 |
| `source-provenance` | 是 | `--source-commit` 非空且 `--source-worktree ∈ {clean, dirty}` |
| `offline-isolation` | 是 | `boundary` 三项为 `none`，全部源文件在白名单内且无 `.token.json` |
| `cluster-count-floor` | 否 | 恒 `UNTESTED` |
| `encounter-identity` | 否 | 恒 `UNTESTED`（v2 缓存不含 encounter/zone ID） |
| `environment-completeness` | 否 | 全部纳入行无缺失维度时 `PASS`，否则 `UNTESTED` |

## 哈希、发布与确定性

- `datasetHash`：对 `{ schema, version, source.files, sets, rows, exclusions, splits }` 的 camelCase 缩进 JSON（`datasetHash = ""`）取 UTF-8 SHA-256 小写十六进制。
- 原子发布：先写 `<out>.staging`，再 `File.Move(..., overwrite: true)`。
- 确定性：所有数组按稳定键序排列，不读挂钟与随机数，相同输入两次输出逐字节一致。
