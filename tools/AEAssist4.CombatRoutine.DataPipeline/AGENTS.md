# AEAssist4.CombatRoutine.DataPipeline — 数据管道

离线数据管道：归一化 FFLogs v2 事件、复核 facts 草案、生成共识轴、构建参考集清单与评分。
**绝对禁止引用世界与业务程序集**：数据管道是外部事实源，不能用自身模拟器当论据（`docs/ai-acr/target-architecture.md`）。
`net10.0`，`Platforms=x64`，输出落点为 `Output/Tools/DataPipeline/`。

## 目录结构

- 直属 `Program.cs`：CLI 入口分发。子命令包含 `facts` / `axes` / `buffs` / `audit` / `score` / `ingest` / `reference`。
- 直属 `JobProfile.cs`：职业 id、状态/动作 id、时间口径与门槛，从 `profiles/{id}.json` 加载；`AE4_JOB` 选职业，默认 `brd`。
- `profiles/`：每职业一份 JSON（当前 `brd.json`），随输出复制。
- `Cache/`：FFLogs v2 缓存与参考序列的只读解码（`meta.json` / `actors.json` / `reference-sequences.jsonl`）。
- `Facts/`：DoT 全局时钟复核，解析事件与跳数分段并输出对账报告。
- `Axes/`：逐秒共识轴，按参考序列连接缓存并进行投票与人工轴对比。
- `Buffs/`：队友 buff 相位分布与覆盖率统计。
- `Top20/`：冻结清单与环境事实采集（`data audit` 产出 `brd-top20-manifest`）。
- `Scoring/`：计分尺子（`data score` 计算 ratio of means、聚类 bootstrap 与单侧置信下界）。
- `Reference/`：序列归一与冻结（`data ingest` 把 v2 缓存归一成 `reference-sequences.jsonl`，`data reference` 把序列冻结成 `manifest.json`）。

### 通用与诗人专属

- 通用：`Cache/`（v2 缓存解码）、`Reference/`（序列归一与冻结）、`Scoring/`（ratio of means、聚类 bootstrap、Holm）。它们只依赖 BCL，不认职业 id。
- 诗人专属：`Axes/`、`Buffs/`、`Facts/`、`Alignment/`、`Top20/` 的算法与字段。id、时长与门槛已移到 `profiles/brd.json`，接新职业时先加 profile，再决定哪些分析器需要职业分支。
- 不拆程序集：通用部分体量小，且报告类型与诗人字段共用同一套 DTO。通用训练/保真测量在 `tools/AEAssist4.CombatRoutine.Training`。

## 引用边界与不变量

1. **纯 BCL 约束**：禁止引用 `AEAssist4`、`AEAssist4.Simulation`、`AEAssist.ACR.BardAI` 或 `Contracts`。由 `DataBoundaryTests` 严格断言保护。
2. **只读输入**：复核已落盘的 v2 事件缓存；零联网、零外部凭据依赖；不修改缓存文件。
3. **轴与时钟权威**：`data axes` 只读人工轴，不覆盖 `Schedules/`；修改必须由人工复核。
4. **确定性与无挂钟**：`--generated-on=` 必须显式指定，严禁读取墙钟时间。
5. **规范缺失表达**：清单中缺失项必须附带具体 `reason`，禁止伪造 0 或默认值。
6. **无代码生成**：本工程不产出 `*.g.cs`，代码生成归属于 `src/AEAssist4.BardAI.Codegen`。

## 子命令与用法

```powershell
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data --help
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data facts --corpus=artifacts/fflogs --report=artifacts/reports/data/facts-dot-clock.json
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data axes --generated-on=2026-10-25 --out=artifacts/reports/axes
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data buffs --generated-on=2026-10-26 --out=artifacts/reports/party-buffs
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data audit --generated-on=2026-10-30 --source-commit=<sha> --source-worktree=dirty --out=artifacts/reports/data/top20-audit.json
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data score --manifest=artifacts/reports/data/top20-audit.json --results=artifacts/reports/data/top20-results.jsonl --generated-on=2026-10-30
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data ingest --corpus=artifacts/fflogs --set=reference
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data reference --corpus=artifacts/fflogs --set=reference
```

- `data facts`：递归扫描缓存目录，去重后分析 DoT 全局时钟对齐并生成报告（`brd-facts-v1`）。
- `data axes`：连接 3 副本参考序列，做动作身份校验（≥99%）与逐秒投票，与人工轴（±1000ms）及草稿对比。
- `data buffs`：归类队友 buff 来源（队友/自己/未知），统计首次挂载与覆盖区间（`brd-party-buffs-v1`）。
- `data audit`：扫描 60 份 parse，提取环境证据并冻结为机读清单（`brd-top20-manifest-v1`，10 项必守门 + 3 项 UNTESTED）。
- `data score`：读取冻结清单与两侧结果，执行报告级聚类 bootstrap，计算单侧 95% 下界与 Holm 校正（`brd-top20-score-v1`）。
- `data ingest`：把**已下载好的** v2 缓存归一成 `<corpus>/<set>/reference-sequences.jsonl`；零网络、零凭据（下载器是 Trainer 的 `fflogs-v2-fetch`）。分类只查 `artifacts/codegen/facts.json`，不猜；诗人身份**按参考集那一行**走（缓存记的是下载那次挑的人，可能不是榜上那位），可 `--actor=<id>` 覆盖。
- `data reference`：把序列冻结成 `manifest.json`（`version 2` 记 `factsHash` + 可复算的 `actionTableHash`，不是 `MechanicsProfileHash`）。

## 退出码

- 0：正常执行完毕且通过门禁。
- 1：门禁失败（`data axes`、`data audit`、`data score` 必守门未通过，或 `data facts` 无可用缓存）。
- 2：参数缺失、文件格式错误或未知命令。

## 验证

```powershell
dotnet build tools/AEAssist4.CombatRoutine.DataPipeline
dotnet test test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64 --filter "FullyQualifiedName~FactsDotClockTests|FullyQualifiedName~AxesConsensusTests|FullyQualifiedName~PartyBuffsTests|FullyQualifiedName~Top20AuditTests|FullyQualifiedName~Top20ScoreTests"
```
