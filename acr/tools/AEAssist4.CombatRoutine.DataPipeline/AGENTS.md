# AEAssist4.CombatRoutine.DataPipeline — 数据管道

纯 BCL 离线数据管道（`net10.0`，`x64`，输出 `Output/Tools/DataPipeline/`）：归一化 FFLogs v2 缓存事件、复核事实草案、生成共识轴、采集环境清单与计算配对评分。

## 直属类型

- `Program`：CLI 入口，分发 `data <ingest|facts|axes|buffs|audit|score|reference|align>`（`Program.cs:38-65`）。
- `DataCli`：命令行取值原语（兼容 `--name=value` 与 `--name value`）及标准失败返回（退出码 2）。
- `JobProfile`（含 `JobStatusIds`、`JobActionIds`、`JobTiming`、`JobThresholds`）：从 `profiles/{id}.json` 加载职业 ID、时间口径与阈值，经环境变量 `AE4_JOB` 选择职业（默认 `brd`）。

## 目录

| 目录 | 职责 |
|---|---|
| `profiles/` | 每职业一份 JSON 配置（当前 `brd.json`），随输出复制 |
| `Cache/` | FFLogs v2 缓存与参考序列只读解码（`meta.json` / `actors.json` / `reference-sequences.jsonl`），职业无关 |
| `Reference/` | `data ingest`（缓存归一为 `reference-sequences.jsonl`）与 `data reference`（冻结 `manifest.json`），职业无关 |
| `Scoring/` | `data score`：等权 ratio of means、报告级聚类 bootstrap 单侧下界与 Holm 校正，职业无关 |
| `Facts/` | `data facts`：DoT 全局时钟对齐与分段报告（`brd-facts-v1`） |
| `Axes/` | `data axes`：逐秒机器共识轴与人工轴对比 |
| `Buffs/` | `data buffs`：队友与自身 buff 相位分布与覆盖率（`brd-party-buffs-v1`） |
| `Top20/` | `data audit`：扫描参考集缓存提取环境证据并冻结清单（`brd-top20-manifest-v1`） |
| `Alignment/` | `data align`：从缓存实测 GCD 间隔、倍率、DoT 宽限与 3 秒跳相位（`brd-facts-alignment-v1`） |

## 依赖边界与不变量

1. **纯 BCL 约束**：禁止引用 `AEAssist4`、`AEAssist4.Simulation`、`AEAssist.ACR.BardAI` 或 `Contracts`（数据管道是外部事实源，不可拿模拟器自身当论据）。
2. **只读零联网**：只读已落盘 v2 缓存与 `host-fixtures/` 静态 JSON；不联网、不读凭据、不改写缓存或人工轴。
3. **确定性与无挂钟**：要求显式传入 `--generated-on=YYYY-MM-DD`，禁止读取系统墙钟。
4. **缺失显式化**：缺失字段或文件须附带具体 `reason` 或落入排除项，禁止以 0 或默认值填充。
5. **不生成代码**：代码生成归 `acr/tools/AEAssist4.JobFacts.Codegen`。

## 命令与退出码

```powershell
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data --help
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data ingest --corpus=artifacts/fflogs --set=reference
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data reference --corpus=artifacts/fflogs --set=reference
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data facts --corpus=artifacts/fflogs --report=artifacts/reports/data/facts-dot-clock.json
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data axes --generated-on=2026-10-25 --out=artifacts/reports/axes
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data buffs --generated-on=2026-10-26 --out=artifacts/reports/party-buffs
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data audit --generated-on=2026-10-30 --source-commit=<sha> --source-worktree=dirty --out=artifacts/reports/data/top20-audit.json
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data score --manifest=artifacts/reports/data/top20-audit.json --results=artifacts/reports/data/top20-results.jsonl --generated-on=2026-10-30
dotnet Output/Tools/DataPipeline/AEAssist4.CombatRoutine.DataPipeline.dll data align --generated-on=2026-10-30
```

- 退出码：`0` 执行完毕且门禁通过；`1` 门禁未通过或无可用缓存；`2` 参数缺失、格式错误或未知命令。

## 验证

```powershell
dotnet build acr/tools/AEAssist4.CombatRoutine.DataPipeline -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64 --filter "FullyQualifiedName~FactsDotClockTests|FullyQualifiedName~AxesConsensusTests|FullyQualifiedName~PartyBuffsTests|FullyQualifiedName~Top20AuditTests|FullyQualifiedName~Top20ScoreTests|FullyQualifiedName~LearnedFactAlignmentTests"
```
