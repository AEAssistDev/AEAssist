# AEAssist4.BardAI.Data — 数据管道（B2 DoT 时钟 + C1/C2 共识轴 + C3 队友 buff 相位已落）

把 FFLogs v2 事件归一、推导 facts 草案、生成共识轴与参考集清单的离线管道。**不引用世界**：facts 与轴不能用我们自己的模拟器当证据，否则是循环论证（`docs/ai-acr/target-architecture.md` 的「两条边界」之一）。`net10.0`（不是 windows TFM）、`Platforms=x64`、输出 `Output/Tools/BardAI.Data/`。

## 目录

- 直属 `Program.cs`：入口 `data --help` / `data <subcommand>`。五个子命令 `ingest` / `facts` / `axes` / `buffs` / `reference`；`facts` / `axes` / `buffs` 已实现，`ingest` / `reference` 仍是桩（退出 2）。
- `Facts/`：B2 的 DoT 全局时钟复核——缓存发现、事件解析、分段/跳数分析、报告序列化。
- `Axes/`：C1/C2 的机器共识轴——参考序列连缓存（身份校验 ≥99%）、`targetabilityupdate` 逐秒投票、人工轴 ±1000 ms 对比门、单 parse 草稿差异分类。`BardAxesCorpus` / `BardAxesEventReader` / `BardAxesParseInput` 也是 `Buffs/` 的缓存连接与事件解码入口。
- `Buffs/`：C3 的队友 buff 相位——`applybuff`/`refreshbuff`/`removebuff` 的 source 分类（队友 / 自己 / 未知）、每份 parse 的首次挂载、时长分布、逐秒覆盖、`n >= 10` 打标。

## 直属类型

`Program`（`public static`，入口 `Main`）。

`Facts/` 下：`FactsDotClockCommand`（参数、发现、读写）、`FactsDotClockAnalyzer`（纯分析）、`FactsParseInput`（一份 parse 的输入）、`FactsDotClockReport` / `FactsDotClockStatus` / `FactsDotClockSegment` / `FactsDotClockCounterexample` / `FactsDotClockSkippedParse`（报告值）。

`Axes/` 下：`BardAxesCommand`（参数、编排、落盘）、`BardAxesCorpus`（索引/连接/身份校验/读缓存）、`BardAxesEvent` + `BardAxesEventType` + `BardAxesEventReader`（事件解码）、`BardAxesParseInput`（一份 parse 的输入，含 actor 清单）、`BardAxesAnalyzer`（纯分析：投票/窗口/对比/门）、`BardAxesReport`（`brd-axes-v1` 与 summary 的报告值）、`BardAxesScheduleAxis` + `BardAxesScheduleReader`（只读人工轴 / 草稿轴）。

`Buffs/` 下：`PartyBuffsCommand`（参数、编排、落盘）、`PartyBuffsAnalyzer`（纯分析：分类、run、施放簇、分布、覆盖）、`PartyBuffsClassifier` + `PartyBuffSourceRole` + `PartyBuffSourceClassification`（队友 / 自己 / 未知源归类）、`PartyBuffQuantiles`（nearest-rank）、`PartyBuffEventType`（三类 buff 事件常量）、`PartyBuffsReport` / `PartyBuffsParseSource` / `PartyBuffsParseSummary` / `PartyBuffsMethod` / `PartyBuffStatusReport` / `PartyBuffActorRef` / `PartyBuffDistribution` / `PartyBuffDurationDistribution` / `PartyBuffOverlap` / `PartyBuffParseRow` / `PartyBuffUnknownSource` / `PartyBuffUnknownStatus` / `PartyBuffWarning` / `PartyBuffsSummaryReport` / `PartyBuffsSummaryRow` / `PartyBuffSummaryWarning`（`brd-party-buffs-v1` 与 summary 的报告值）。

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
```

- `data facts`：默认 `--corpus=artifacts/fflogs`、`--report=artifacts/reports/data/facts-dot-clock.json`；`--fight=<id>` 只看一场。**递归**找 `<root>/**/<reportCode>/f<fight>/{meta,actors,events}`，按 `(reportCode, fightId)` 去重（同一场在 `v2/`、`v2-101-aX/`、`v2-www/` 各一份只算一次）；只读缓存，不写缓存、不建世界。
- `data axes`：默认三个集（`reference`→lindwurm、`reference-101`→m1s、`reference-102`→m2s）；`--set=` / `--fight=` / `--confidence=0.8` / `--corpus=` / `--schedules=`。按 `reference-sequences.jsonl` 的 20 条 `(reportId, fightId)` 连缓存，诗人 actor 用序列 id 并做动作序列身份校验（≥99%）；逐秒投票成窗后与 `test/AEAssist4.Simulation/Schedules/<fight>.json` 对比（起止各 1000 ms），并比 `artifacts/fflogs/schedules/<fight>-draft.json`。**只读**人工轴，不覆盖 `Schedules/`。契约见 `docs/contracts/brd-axes-v1.md`。
- `data buffs`：同一套三个集与 `--set=` / `--fight=` / `--corpus=`，`--generated-on=` 必填；把 `applybuff`/`refreshbuff` 按「源 = 队友 / 自己 / 未知」分 section，落每份 parse 的首次挂载、时长、逐秒覆盖与 `n >= 10` 打标；写 `<out>/<fight>.json` + `summary.json`。契约见 `docs/contracts/brd-party-buffs-v1.md`。
- 退出码：正常 **0**；参数/语料/缓存/人工轴缺失或格式错误 **2**；`data axes` 门失败 **1**（`no-baseline` 仍是 0）；`data facts` 找到 0 份可用缓存 **1**。`ingest` / `reference` 仍打印「lands with B2/B5」并退出 2；未知命令/子命令 2。
- 报告字段与判定规则见 `docs/contracts/brd-facts-v1.md` 的「附录：B2 DoT 全局时钟复核报告」、`docs/contracts/brd-axes-v1.md` 与 `docs/contracts/brd-party-buffs-v1.md`。

## 验证

```powershell
dotnet build tools/AEAssist4.BardAI.Data
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data --help
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data facts --corpus=artifacts/fflogs --report=artifacts/tmp/facts-dot-clock.json
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data axes --generated-on=2026-10-25 --out=artifacts/reports/axes
dotnet Output/Tools/BardAI.Data/AEAssist4.BardAI.Data.dll data buffs --generated-on=2026-10-26 --out=artifacts/reports/party-buffs
dotnet test test/AEAssist4.BardAI.Fidelity -c Debug -p:Platform=x64 --filter "FullyQualifiedName~FactsDotClockTests|FullyQualifiedName~AxesConsensusTests|FullyQualifiedName~PartyBuffsTests"
```

## 不做什么

- 不引用 `Simulation` / `BardAI` / Core / Contracts：数据推导不能读"我们自己的模型"。
- 不实现 `ingest` / `reference` 的正文；B2/B5 再落。
- `data axes` 不覆盖 `Schedules/`：人工轴是权威，机器轴只写 `artifacts/reports/axes/`；改轴必须经人复核。
- `data buffs` 不改 `Schedules/`、不改训练策略、不建世界；队友 buff 归不了类就写 `unknownSources[]`，不猜宠物归属、不把 LimitBreak 伪 actor 当队友。
- `data facts` / `data axes` / `data buffs` 不做真机探针、不建世界、不改缓存：只复核已落盘的 v2 事件。
- 不写 `*.g.cs`：生成物归 `src/AEAssist4.BardAI.Codegen`。
