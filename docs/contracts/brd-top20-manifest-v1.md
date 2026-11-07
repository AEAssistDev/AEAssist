> 回答什么问题 / 读者 / 不回答什么：回答 R0.1/R0.2 冻结清单的**机读形状**——哪 60 份 parse、身份与已知性怎么记、按什么规则切分、哪些候选被排除、来源与边界如何留痕，以及 R1.3 起每行携带的逐 parse `EnvironmentSpec`（`worldFacts` 与 `policyForecast` 分栏）；读者是跑 R0 审计、给 R1 训练准备输入、判断「这批数据能不能用来认证」的人。不回答计分与统计（见 review §3.5/§3.6 与 R0.3）、不回答伤害认证与 Top20 验收（见 review §3.6/§5）、不回答采集与下载（`data ingest` 仍以退出码 2 报未实现）。

# Top20 冻结清单契约（v1）

> 状态：**schema `brd-top20-manifest` v1 已实装**（2026-10-30，`data audit`）。13 条门禁中 10 条必守、3 条显式 UNTESTED。清单**不是**训练许可：装备与武器伤害仍 unknown，有效伤害口径与统计规则尚未冻结，R5 认证不读这份清单当通过证据。

## 命令

```powershell
$h = git rev-parse --short HEAD
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data audit `
  --corpus=artifacts/fflogs --out=artifacts/reports/data/top20-audit.json `
  --generated-on=2026-10-30 --source-commit=$h --source-worktree=dirty
```

- `--generated-on=YYYY-MM-DD` 必填：命令从不读挂钟，同一输入两次运行逐字节相同。
- `--source-commit` 与 `--source-worktree=clean|dirty|unknown` 记来源；缺 commit 或 worktree 仍是 `unknown` 时 `source-provenance` 失败（退出码 1）。
- `--set=reference|reference-101|reference-102` 可重复，默认三个参考集全跑。
- `--schedules` 指向声明文件所在目录，默认 `test/AEAssist4.Simulation/Schedules`；`--out` 落在语料目录内直接以退出码 2 拒绝。
- 退出码：0 = 必守门全 PASS；1 = 有必守门未 PASS；2 = 参数 / 语料 / 序列文件错误（含语料目录不存在、`reference-sequences.jsonl` 缺失）。

## 边界

`data audit` 只读 `<corpus>/<group>/<report>/f<fight>/{meta.json,actors.json,events.jsonl}`、`<corpus>/<set>/reference-sequences.jsonl` 与 schedule 声明文件。**不联网、不读凭据、不读 `.token.json`、不写语料、不覆盖参考序列或 schedule**。清单的 `boundary` 段把这条边界写成三行常量（`networkAccess` / `credentialsRead` / `corpusWrites` = `none`）与 `readFileKinds` 白名单，`offline-isolation` 门禁逐份源文件核对白名单。

## 顶层 schema

| 字段 | 含义 |
|---|---|
| `schema` / `version` | `brd-top20-manifest` / `1` |
| `generatedOn` | `--generated-on` 原文（`YYYY-MM-DD`） |
| `generator` | `{ assembly, command }` |
| `source` | `{ corpusRoot, sourceCommit{knownness,value,source,reason}, sourceWorktree, files[], cacheDirectories, incompleteCacheDirectories[], unusedCacheKeys[] }` |
| `sets[]` | 逐参考集：`{ set, fight, referenceFile, sequencesSeen, rowsIncluded, rowsExcluded, independentReports, encounter{...}, zone{...}, patch{...} }` |
| `rows[]` | 见下节；顺序 = 参考序列文件顺序（rank 升序） |
| `exclusions[]` | `{ parseId, set, rank, report, fightId, reason, detail }`，按集内 rank 顺序 |
| `clusters` | `{ reports[], players[], floor{status, minimumRequired, detail} }` |
| `splits` | `{ rule, modulus, sealedAvailable, assignments[], rowsBySplit[], coverageBySet[], leakage[] }` |
| `gates[]` | `{ id, required, status, detail }`，固定顺序 |
| `counts` | `{ sequencesSeen, rowsIncluded, rowsExcluded, reportClusters, playerClusters }` |
| `boundary` | 见「边界」 |
| `datasetHash` | 见「数据集 hash 与发布」 |

## 行 schema

| 字段 | 含义 |
|---|---|
| `identity` | `{ parseId, set, fightName, rank, report, fightId, bardActorId, player }`；`parseId` = `<set>#<rank:D2>`；`bardActorId` 是参考序列声明的诗人 actor |
| `fight` | `{ startTimeMs, durationMs, kill, encounter{knownness,value,source,reason}, zone{...}, patch{...} }`；`startTimeMs`/`durationMs`/`kill` 取自被选中缓存的 `meta.json` |
| `reportGroup` / `playerGroup` / `playerGroupKnownness` | `report:<reportCode>` / `bard:<player>`（无名字时 `bard:actor:<id>`，knownness `unknown`） |
| `split` / `splitBucket` | 冻结划分，见「划分」 |
| `cache` | `{ cachePath, identityHitRate, metaEventCount, actualEventCount, eventCountMatches, sourceFiles[], candidates[] }`；`sourceFiles` 三份文件的 `{path,bytes,sha256}`，`candidates` = 同 key 的全部完整缓存及其身份命中率与是否选中 |
| `environment` | `{ hash, completeness, missing[], worldFacts, policyForecast }`；`worldFacts` 逐维给证据（`fightStart`/`durationMs`/`bossActorId`/`targetability[]`/`geometry[]`/`partyBuffs[]`/`itemUses[]`/`deaths[]`/`prePullSource`），`policyForecast` 分列 `revealed[]` 与 `withheld[]`；`completeness` 由实际缺项决定，`missing` 逐维点名 |
| `observations[]` | 见「已知性」；固定 8 个 key：`attributes`、`substats`、`main-stat`、`gear`、`weapon-damage`、`food`、`party-buffs`、`potion` |
| `digest` | `{ lines, types[], firstTimestampMs, lastTimestampMs, actorCount, bossActorIds[], bardCastEvents, bardDamageEvents, combatantInfoPresent }`；`types` 按类型名排序，`bossActorIds` 只保留本场事件里出现过的 Boss actor |

### `environment` 的九个维度

`worldFacts` 是「世界知道什么」，`policyForecast` 是「规划器在线时能看到什么」。两栏必须分开：把整场轨迹塞进规划器的可见输入，就等于给它预知能力，而那种读数不能外推到实战。

| 维度 | 证据来源 | 现状 |
|---|---|---|
| `fightStart` / `durationMs` | `meta.json` 的 `startTime` / `durationMs` | 60/60 known |
| `bossActorId` | `actors.json` 的 `subType = Boss` 且本场事件里出现过 | 找不到时记 unknown，不写 actor 0 |
| `targetability[]` | `targetabilityupdate` 的 `targetable` | **只记确实变过的窗口**；第一条之前按可选中记但 `basis` 写明是假设 |
| `geometry[]` | `cast` 的 `*Resources` 里的 `(x, y)`，按 actor 聚成包围盒 | 1444 个包络；`samples` 说明背后有多少个点 |
| `partyBuffs[]` | 队友的 `applybuff` / `refreshbuff` / `removebuff`，**只收 target 是诗人自己的** | 2835 条窗；诗人自己给自己上的不计入 |
| `itemUses[]` | `cast` 里 guid ≥ `ItemGuidFloor`（1 000 000）的诗人提交 | 103 次；`atMs` 可为负（预拉药） |
| `deaths[]` | `death` 事件 | 75 次 |
| `prePullSource` | `combatantinfo.auras` | 语料无任何 `timestamp < startTime` 的事件，起手前状态只能来自 aura 列表 |

`refresh` 是「还在，再续一段」而不是「重新开始」：窗口起点始终是首次施加的时刻。把起点挪到刷新时刻会让一条 20 秒的增益看起来只持续了 14 秒，而「这个 buff 什么时候开始覆盖」正是判断团辅对齐时唯一要看的东西。

## 已知性

四个值：`known` / `declared` / `partial` / `unknown`。

- `known`：字段值来自本次实际读到的证据，`source` 指到具体文件与事件（例：`<cache>/events.jsonl@combatantinfo:2364489`）。
- `declared`：值只来自**文件声明**（schedule 的 `encounter` / `zone` / `patch`、参考序列里的 player 名），`source` 指到声明文件的**行号**。声明不是复核：`encounter-identity` 因此是 UNTESTED。
- `partial`：有一部分证据但不完整，`source` + `reason` 都必填（例：`combatantinfo` 只有部分属性字段）。
- `unknown`：`values` 与 `auras` 必须为空，`reason` 必填。**禁止**把 unknown 写成 0、`false`、空数组或默认装备。

规则由 `unknown-never-zero` 门禁逐行逐 observation 检查；`attributes` 缺字段记 `partial` 并列出缺了哪些键，`substats` / `main-stat` 一个键都没有时直接记 `unknown`，不是空字典。

## 排除原因

| `reason` | 触发条件 | 处置 |
|---|---|---|
| `cache-absent` | 语料里没有该 `report/fight` 的 `meta.json` | 排除该行，门禁 `cache-completeness` 不受影响 |
| `cache-invalid` | 有目录但 `meta.json` 坏、或 `events.jsonl` / `actors.json` 缺失、或事件行不是合法 JSON | 排除该行，同目录坏数据进 `source.incompleteCacheDirectories` |
| `identity-mismatch` | 全部候选缓存的动作序列身份命中率都 < 0.99 | 排除该行；`detail` 给出最佳命中率与路径 |
| `event-count-mismatch` | 选中缓存 `meta.eventCount` ≠ `events.jsonl` 实际行数 | 排除该行并让 `cache-completeness` 失败（宁可 fail-closed，不训练半份数据） |
| `duration-missing` | `meta.durationMs` 不为正 | 排除该行 |

排除条目只记不删：清单同时列 `sequencesSeen` = `rowsIncluded + rowsExcluded`，`frozen-candidate-list` 门禁核对这个恒等式，事后换样本会让门禁失败。

## 候选缓存选择

同一 `report/fight` 可能有多份缓存（不同目录、不同 `bardActorId`）。选择规则按序：动作序列身份命中率降序 → `meta.bardActorId` 与参考序列一致优先 → 路径升序。全部候选的名字都进 `cache.candidates[]`，`selected` 标出被选中那份。命中率 = 参考序列的 cast 键（100 ms 桶 + ability guid）在缓存里被复现的比例；低于 0.99 视作不是同一名诗人的同一场战斗。

## 划分

- 规则写死在 `splits.rule`：`bucket = big-endian uint32 of SHA256(utf8(reportCode))[0..4] % 10; 0-5 train, 6-7 validation, 8-9 calibration; per report, never per row`。
- 单位是 **report**，不是行：同一 report 的多名诗人 actor 永远同 split。`leakage` 非空即 `split-report-disjoint` 失败。
- `sealedAvailable` 恒为 `false`：现有 60 份都是 dev 可见数据，train/validation/calibration 只是 dev 域内的三种用途，没有封存集；标定也是被碰过的数据，不能当最终认证。
- `coverageBySet[]` 逐参考集给出 train/validation/calibration 行数；任一层为空不会让门禁失败，但下游必须按实际覆盖声明结论。

## 分组与有效样本

- `clusters.reports[]` 的 id 是 `report:<reportCode>`；同一 report 里多名诗人 actor 是**一份报告的多个 actor**，不是多场独立战斗。
- `clusters.players[]` 的 id 是 `bard:<player>`，`knownness` 为 `declared`（只有名字证据；不跨区去重，名字相同不等于同一人）。同一名字出现在多份 report 时相关性真实存在，必须按玩家聚集，不能当独立样本。
- `clusters.floor.status` 恒为 `UNTESTED`：每个副本的最小有效 report / cluster 数**尚未**预登记；review §3.1 明确旧的「n≥10 KPI」规则不能替代新的认证样本设计。这个维度不许由实现者临时编一个阈值。

## 门禁

| id | 必守 | PASS 条件 |
|---|---|---|
| `manifest-schema` | 是 | `schema`/`version` 常量正确，`generatedOn` 是 `YYYY-MM-DD` |
| `cache-completeness` | 是 | 无 incomplete 缓存目录，且无 `event-count-mismatch` 排除 |
| `sequence-identity` | 是 | 至少一行，且每行身份命中率 ≥ 0.99 |
| `unknown-never-zero` | 是 | 每个 `unknown` 无值且有 `reason`；每个非 `unknown` 有 `source` |
| `report-clustering` | 是 | 每行 `reportGroup` = `report:<report>`，且分组数 = report 数 |
| `split-report-disjoint` | 是 | 每 report 唯一 split、行与赋值一致、`leakage` 为空 |
| `frozen-candidate-list` | 是 | 每个集 `sequencesSeen = rowsIncluded + rowsExcluded` |
| `declaration-source` | 是 | schedule 文件可读，且 `encounter`/`zone`/`patch` 与 `Top20Declarations` 常量逐项相等 |
| `source-provenance` | 是 | `--source-commit` 非空且 `--source-worktree` ∈ {clean, dirty} |
| `offline-isolation` | 是 | 边界三行皆为 `none`，且所有源文件路径落在白名单内、无 `.token.json` |
| `cluster-count-floor` | 否 | 恒 UNTESTED（最小有效样本数未预登记） |
| `encounter-identity` | 否 | 恒 UNTESTED（v2 缓存不带 encounter/zone id，身份只能靠文件声明） |
| `environment-completeness` | 否 | 逐行统计缺项维度；只有全部行都不缺才可能 PASS。现状：`potion-conditions` 60/60、`target-lifecycles` 60/60 |

必守门任一非 PASS → 退出码 1，清单照写（失败本身是要留档的证据）。

## 数据集 hash 与发布

`datasetHash` = SHA256（hex，小写）over `{schema, version, source.files, sets, rows, exclusions, splits}` 的 camelCase、缩进 JSON 序列化（该次序列化里 `datasetHash` 为空串）。时间戳、门禁、计数、`boundary` 不参与 hash：它们不改变「冻结了哪批数据」。

发布顺序：先写 `<out>.staging`，再 `File.Move(..., overwrite: true)` 原子替换。读者只会看到上一版完整清单或这一版完整清单，不会读到混合代。

## 确定性

同一语料、同一参数、同一 `--generated-on` 两次运行**逐字节相同**。为此：文件按相对路径序数排序；行按参考序列文件顺序；`cache.candidates` 按选择规则排序；`clusters` / `splits.assignments` / `unusedCacheKeys` 按 id 排序；`types` 按类型名排序；不读挂钟、不用随机数、不写绝对路径进 hash 以外的派生字段。

## 当前读数（`generated-on=2026-10-30`，HEAD `193199e` + dirty worktree）

- 60 行、0 排除；60 个 report 分组（三集各 20 份，无同报告多 actor 重复）、53 个玩家分组：6 名玩家出现在 2 份以上 report（其中 1 名 3 份），玩家层相关性真实存在。
- 划分：`train/validation/calibration` = 35/11/14；逐集 `reference` 9/5/6、`reference-101` 14/2/4、`reference-102` 12/4/4。
- 缓存：91 个目录全部完整，21 个 key 未被任何参考集引用（重复副本与探针目录），清单逐 key 列出，`incompleteCacheDirectories` 为空。
- 已知性：`attributes` known 21 / partial 39；`substats` known 21 / unknown 39；`main-stat` known 21 / unknown 39；`gear` unknown 60；`weapon-damage` unknown 60；`potion` unknown 60；`food` partial 58 / unknown 2；`party-buffs` partial 58 / unknown 2。
- 结论边界：装备与武器伤害在整批数据里都不可得（v2 `combatantinfo.gear` 为空数组），因此这批数据目前只能支撑「属性已知」的模型校准，不能支撑按装备重算伤害的认证；`EnvironmentSpec` 仍是 partial，只缺两项——`potion-conditions`（药级按物品 guid 可分，库存与初始 CD 的 v2 缓存没有）与 `target-lifecycles`（`targetabilityupdate` 全语料仅 901 条、多数 parse 为 0，只能记「确实变过」的窗口）。60 行实测：几何 1444 个 actor 包络、队友增益 2835 条窗、物品使用 103 次、死亡 75 次。
