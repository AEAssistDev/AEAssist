# AEAssist4.BardAI.Data — 数据管道（B2 DoT 时钟 + C1/C2 共识轴 + C3 队友 buff 相位已落）

把 FFLogs v2 事件归一、推导 facts 草案、生成共识轴与参考集清单的离线管道。**不引用世界**：facts 与轴不能用我们自己的模拟器当证据，否则是循环论证（`docs/ai-acr/target-architecture.md` 的「两条边界」之一）。`net10.0`（不是 windows TFM）、`Platforms=x64`、输出 `Output/Tools/BardAI.Data/`。

## 目录

- 直属 `Program.cs`：入口 `data --help` / `data <subcommand>`。七个子命令 `ingest` / `facts` / `axes` / `buffs` / `audit` / `score` / `reference`；`facts` / `axes` / `buffs` / `audit` / `score` 已实现，`ingest` / `reference` 仍是桩（退出 2）。
- `Cache/`：v2 缓存与参考序列的只读解码——`meta.json` / `actors.json` / `reference-sequences.jsonl`，全部字段可空且不抛；`Axes/` 与 `Top20/` 共用这一层。
- `Facts/`：B2 的 DoT 全局时钟复核——缓存发现、事件解析、分段/跳数分析、报告序列化。
- `Axes/`：C1/C2 的机器共识轴——参考序列连缓存（身份校验 ≥99%）、`targetabilityupdate` 逐秒投票、人工轴 ±1000 ms 对比门、单 parse 草稿差异分类。`BardAxesCorpus` / `BardAxesEventReader` / `BardAxesParseInput` 也是 `Buffs/` 的缓存连接与事件解码入口。
- `Buffs/`：C3 的队友 buff 相位——`applybuff`/`refreshbuff`/`removebuff` 的 source 分类（队友 / 自己 / 未知）、每份 parse 的首次挂载、时长分布、逐秒覆盖、`n >= 10` 打标。
- `Top20/`：R0.1/R0.2 的冻结清单 + R1.3 的逐 parse 环境——`data audit` 把三个参考集的 60 份 parse 冻结成带身份、已知性、SHA256、报告级分组与划分的机读清单，每行再带一份 `EnvironmentSpec`（`worldFacts` 与 `policyForecast` 分栏）；缓存只读、零联网、零凭据、不写语料。
- `Scoring/`：R0.3 的计分尺子——`data score` 读冻结清单 + 两侧逐份结果，算等权 ratio of means、按 report 聚类的配对 bootstrap、单侧 5 % 分位下界、Holm 多重校正与按方向的 KPI 界；不联网、不读凭据、不读模型权重、不重算伤害。

## 直属类型

`Program`（`public static`，入口 `Main`）。

`Facts/` 下：`FactsDotClockCommand`（参数、发现、读写）、`FactsDotClockAnalyzer`（纯分析）、`FactsParseInput`（一份 parse 的输入）、`FactsDotClockReport` / `FactsDotClockStatus` / `FactsDotClockSegment` / `FactsDotClockCounterexample` / `FactsDotClockSkippedParse`（报告值）。

`Axes/` 下：`BardAxesCommand`（参数、编排、落盘）、`BardAxesCorpus`（索引/连接/身份校验/读缓存）、`BardAxesEvent` + `BardAxesEventType` + `BardAxesEventReader`（事件解码）、`BardAxesParseInput`（一份 parse 的输入，含 actor 清单）、`BardAxesAnalyzer`（纯分析：投票/窗口/对比/门）、`BardAxesReport`（`brd-axes-v1` 与 summary 的报告值）、`BardAxesScheduleAxis` + `BardAxesScheduleReader`（只读人工轴 / 草稿轴）。

`Buffs/` 下：`PartyBuffsCommand`（参数、编排、落盘）、`PartyBuffsAnalyzer`（纯分析：分类、run、施放簇、分布、覆盖）、`PartyBuffsClassifier` + `PartyBuffSourceRole` + `PartyBuffSourceClassification`（队友 / 自己 / 未知源归类）、`PartyBuffQuantiles`（nearest-rank）、`PartyBuffEventType`（三类 buff 事件常量）、`PartyBuffsReport` / `PartyBuffsParseSource` / `PartyBuffsParseSummary` / `PartyBuffsMethod` / `PartyBuffStatusReport` / `PartyBuffActorRef` / `PartyBuffDistribution` / `PartyBuffDurationDistribution` / `PartyBuffOverlap` / `PartyBuffParseRow` / `PartyBuffUnknownSource` / `PartyBuffUnknownStatus` / `PartyBuffWarning` / `PartyBuffsSummaryReport` / `PartyBuffsSummaryRow` / `PartyBuffSummaryWarning`（`brd-party-buffs-v1` 与 summary 的报告值）。

`Cache/` 下：`FflogsCacheJson`（可空读字段 + `FloorDiv100` 时间桶）、`FflogsCacheReader`（`meta.json` / `actors.json`）、`FflogsReferenceSequences`（参考序列 + 动作键集合）。

`Top20/` 下：`Top20AuditCommand`（参数、编排、落盘、按门打印）、`Top20Audit`（编排：索引缓存、逐份建行、分组、划分、门判定）、`Top20CacheScan`（单目录流式扫描 + 逐文件 SHA256 + R1.3 环境证据采集）、`Top20EnvironmentEvidence`（证据载体：可选中翻转 / 几何包络 / 队友增益 / 物品使用 / 死亡）、`Top20EnvironmentBuilder`（把证据折成 `EnvironmentSpec`：窗口合并、缺项点名、哈希定稿）、`Top20Declarations`（三个参考集的副本/encounter/zone/patch 与 schedule 行号常量）、`Top20ScheduleReader`（只读 schedule 声明）、`Top20SplitPlanner`（按 report 的 SHA256 分桶划分）、`Top20ManifestWriter`（dataset hash + staging 原子发布）、`Top20Manifest` / `Top20ManifestRow`（`brd-top20-manifest` 的报告值，含 `Top20Environment` / `Top20WorldFacts` / `Top20PolicyForecast` / `Top20TargetabilityWindow` / `Top20BuffWindow` 环境形状与 `Top20GateStatus` / `Top20Knownness` 常量）。

`Scoring/` 下：`Top20ScoreCommand`（参数、编排、落盘、按门打印）、`Top20ScoreCalculator`（纯统计：配对、按 report 聚类重采样、分位、Holm、KPI 界、主张与门）、`Top20ScoreManifest`（只读冻结清单的配对所需列）、`Top20ScoreInput` + `Top20ScoreSides`（两侧结果 JSONL 解码）、`Top20ScoreRequest` + `Top20ModelErrorCertificate` + `Top20ScoreJson`（输入与原子发布）、`ScoreRandom`（SplitMix64 + FNV-1a 种子流）、`Top20ScoreModel`（`brd-top20-score-v1` 的报告值：`Top20ScoreReport` / `Top20ScoreSettings` / `Top20ScoreSettingsLink` / `Top20ScoreInputs` / `Top20ScoreRatio` / `Top20ScoreFight` / `Top20ScoreKpi` / `Top20ScoreKpiDeclaration` / `Top20ScoreKpiDeclarations` / `Top20ScoreParseRow` / `Top20ScorePrecisionRow` / `Top20ScoreExclusion` / `Top20ScoreGate` / `Top20ScoreBoundary` / `Top20ScoreClaims` / `Top20ScorePair`，含 `Top20ScoreQuantiles` / `Top20ScoreDirections` / `Top20ScoreToleranceKinds` 常量）。

## 引用边界

只允许 BCL。**不得**引用 `AEAssist4` / `AEAssist4.Simulation` / `AEAssist.ACR.BardAI`（也不得引用 `Contracts` / `Codegen` / `Shared`）。这条边界由 `test/AEAssist4.BardAI.Fidelity` 的 `DataBoundaryTests` 两道断言钉住：程序集引用 ⊆ BCL 白名单；csproj 里没有 ProjectReference、没有指向自己目录外的 `Compile Include`。在 csproj 里加引用之前先想清楚是不是在拿世界当证据。

## 命令与退出码

```powershell
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data --help   # 0
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data facts `
  --corpus=artifacts/fflogs --report=artifacts/reports/data/facts-dot-clock.json   # 0
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data axes `
  --generated-on=2026-10-25 --out=artifacts/reports/axes   # 0；门失败 1
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data buffs `
  --generated-on=2026-10-26 --out=artifacts/reports/party-buffs   # 0
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data audit `
  --generated-on=2026-10-30 --source-commit=<sha> --source-worktree=dirty `
  --out=artifacts/reports/data/top20-audit.json   # 0；必守门失败 1
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data score `
  --manifest=artifacts/reports/data/top20-audit.json `
  --results=artifacts/reports/data/top20-results.jsonl `
  --generated-on=2026-10-30 --repetitions=10000 --seed=20261030   # 0；必守门失败 1
```

- `data audit`：只读 `artifacts/fflogs` 下的 `{meta,actors,events}`、三个参考集的 `reference-sequences.jsonl` 与 `test/AEAssist4.Simulation/Schedules/<fight>.json`；把 60 份 parse 冻结成 `brd-top20-manifest` v1：身份、逐份已知性（属性 / 装备 / 武器伤害 / 食物 / 队友 buff / 药水）、三文件 SHA256、报告级分组、按 report 的 SHA256 分桶划分、排除清单与 13 条门（10 必守 + 3 显式 UNTESTED）。`--generated-on=` 必填，从不读挂钟；`--out` 落在语料内直接退出 2。契约见 `docs/contracts/brd-top20-manifest-v1.md`。

- `data facts`：默认 `--corpus=artifacts/fflogs`、`--report=artifacts/reports/data/facts-dot-clock.json`；`--fight=<id>` 只看一场。**递归**找 `<root>/**/<reportCode>/f<fight>/{meta,actors,events}`，按 `(reportCode, fightId)` 去重（同一场在 `v2/`、`v2-101-aX/`、`v2-www/` 各一份只算一次）；只读缓存，不写缓存、不建世界。
- `data axes`：默认三个集（`reference`→lindwurm、`reference-101`→m1s、`reference-102`→m2s）；`--set=` / `--fight=` / `--confidence=0.8` / `--corpus=` / `--schedules=`。按 `reference-sequences.jsonl` 的 20 条 `(reportId, fightId)` 连缓存，诗人 actor 用序列 id 并做动作序列身份校验（≥99%）；逐秒投票成窗后与 `test/AEAssist4.Simulation/Schedules/<fight>.json` 对比（起止各 1000 ms），并比 `artifacts/fflogs/schedules/<fight>-draft.json`。**只读**人工轴，不覆盖 `Schedules/`。契约见 `docs/contracts/brd-axes-v1.md`。
- `data buffs`：同一套三个集与 `--set=` / `--fight=` / `--corpus=`，`--generated-on=` 必填；把 `applybuff`/`refreshbuff` 按「源 = 队友 / 自己 / 未知」分 section，落每份 parse 的首次挂载、时长、逐秒覆盖与 `n >= 10` 打标；写 `<out>/<fight>.json` + `summary.json`。契约见 `docs/contracts/brd-party-buffs-v1.md`。
- `data score`：只读冻结清单、两侧逐份结果 JSONL 与可选的误差证书 / KPI 声明；主判据是等权 ratio of means（`Σ A_i / Σ H_i`），重采样单位是整份 report 聚类，单侧 95 % 下界取 5 % 分位，多战斗默认 Holm，KPI 按 `atLeast` 取 5 % 分位、`atMost` 取 97.5 % 分位且容差在同一份重采样样本上重算。无模型误差证书只发 in-model 读数；`thresholds-frozen` 恒 UNTESTED。契约见 `docs/contracts/brd-top20-score-v1.md`。
- 退出码：正常 **0**；参数/语料/缓存/人工轴/结果文件缺失或格式错误 **2**；`data axes` 门失败 **1**（`no-baseline` 仍是 0）；`data facts` 找到 0 份可用缓存 **1**；`data audit` / `data score` 有必守门未 PASS **1**（报告照写）。`ingest` / `reference` 仍打印「lands with B2/B5」并退出 2；未知命令/子命令 2。
- 报告字段与判定规则见 `docs/contracts/brd-facts-v1.md` 的「附录：B2 DoT 全局时钟复核报告」、`docs/contracts/brd-axes-v1.md` 与 `docs/contracts/brd-party-buffs-v1.md`。

## 验证

```powershell
dotnet build tools/AEAssist4.BardAI.Data
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data --help
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data facts --corpus=artifacts/fflogs --report=artifacts/tmp/facts-dot-clock.json
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data axes --generated-on=2026-10-25 --out=artifacts/reports/axes
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data buffs --generated-on=2026-10-26 --out=artifacts/reports/party-buffs
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data audit --generated-on=2026-10-30 --source-commit=<sha> --source-worktree=dirty --out=artifacts/reports/data/top20-audit.json
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data score --results=artifacts/reports/data/top20-results.jsonl --generated-on=2026-10-30
dotnet test test/AEAssist4.BardAI.Fidelity -c Debug -p:Platform=x64 --filter "FullyQualifiedName~FactsDotClockTests|FullyQualifiedName~AxesConsensusTests|FullyQualifiedName~PartyBuffsTests|FullyQualifiedName~Top20AuditTests|FullyQualifiedName~Top20ScoreTests"
```

## 不做什么

- 不引用 `Simulation` / `BardAI` / Core / Contracts：数据推导不能读"我们自己的模型"。
- 不实现 `ingest` / `reference` 的正文；B2/B5 再落。
- `data axes` 不覆盖 `Schedules/`：人工轴是权威，机器轴只写 `artifacts/reports/axes/`；改轴必须经人复核。
- `data buffs` 不改 `Schedules/`、不改训练策略、不建世界；队友 buff 归不了类就写 `unknownSources[]`，不猜宠物归属、不把 LimitBreak 伪 actor 当队友。
- `data audit` 不联网、不读凭据、不写语料、不打包模型：凭据只属于采集侧（`data ingest`）；清单里 `unknown` 必须有 reason，不许写 0/`false`/空数组/默认装备；不编造最小有效样本数——`cluster-count-floor` 保持 UNTESTED。
- `data facts` / `data axes` / `data buffs` 不做真机探针、不建世界、不改缓存：只复核已落盘的 v2 事件。
- 不写 `*.g.cs`：生成物归 `src/AEAssist4.BardAI.Codegen`。
