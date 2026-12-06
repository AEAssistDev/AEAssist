# AEAssist4.JobPack.Bard — 诗人职业包

诗人职业内容包：动作表、量谱模型与规则、生成事实、动画锁档位、应对轴解析、真机量谱载荷与 `WORLD` 探针诗人段。程序集名 `BardAI.jobpack`，产物落 `Output/<配置>/ACR/BardAI/BardAI.jobpack.dll`（与入口 `BardAI.dll` 同目录，`JobPackCatalog` 按 `<目录名>.jobpack.dll` 发现）。

入口 `BardJobPack` 由宿主经 `Activator.CreateInstance` 实例化为单例；本工程无 DI 注册。

## 直属类型

| 文件 | 顶层类型 | 职责 |
|---|---|---|
| `BardJobPack.cs` | `BardJobPack` | `IJobPack` 入口：`Id`、`Job`、`GaugeKind`、`FactsHash`（转 `GeneratedFacts.FactsHash`）、`World`、`Client` |
| `BardJobWorld.cs` | `BardJobWorld` | `IJobWorld`：动作表（含按动画锁档位取表）、药水、量谱规则、增伤与速率、威力/命中缩放、时间口径 |
| `BardJobClient.cs` | `BardJobClient` | `IJobClient`：真机量谱载荷 `JobGaugePayload`、钳位上界、探针 tracker、时间轴 `jobGauge` 与调试面板字段 |
| `BardActionIds.cs` | `BardActionIds` | 1–100 级诗人动作与通用职能技规范/替换 ID 唯一事实源 |
| `BardJobStatusIds.cs` | `BardJobStatusIds` | 诗人及远敏状态 ID 唯一事实源（DoT、增伤/发动率、proc、团减互斥） |
| `BardActionTable.cs` | `BardActionTable` | `BardDefaults`（`BardActionTable.cs:91`）全部 `SimulatedActionSpec` 与等级过滤，是 `facts.json` 上游源头 |
| `BardGaugeModel.cs` | `BardGaugeModel` | `JobGaugeModel` 实现：战歌、诗心、灵魂之声、尾声、军神加护/遗志、诗心判定与复唱推进 |
| `BardGaugeFacts.cs` | `BardGaugeFacts` | 量谱数值事实与 Muse 曲线（判定间隔、概率、上限、时长） |
| `BardGaugeEffects.cs` | `BardGaugeEffects` | 量谱效果与规则表组装 |
| `BardGaugeExtensions.cs` | `BardGaugeExtensions` | 诗人量谱辅助扩展方法（尾声计数等） |
| `BardJobFacts.cs` | `BardJobFacts` | 面向包与世界的事实别名，数值取自 `Generated/Facts.g.cs` |
| `BardLockProfile.cs` | `BardLockProfile` | 动画锁档位映射（`Default` 原表 / `Stress` 压力档） |
| `BardLockProfileKind.cs` | `BardLockProfileKind` | 动画锁档位枚举（`Default` / `Stress`） |
| `BardProbeTracker.cs` | `BardProbeTracker` | `WORLD` 行诗人段（`gauge` / `songProc` / `muse` / `link`），每探针一实例 |
| `BardProbeLines.cs` | `BardProbeLines` | 诗人专属探针字段名与标签常量 |
| `BardResponse.cs` | `BardResponse`（及子记录） | 诗人应对轴纯值（`bard-response-v1`）：爆发窗、歌轴、窗头槽位、暂缓与 DoT 禁刷 |
| `BardResponseHash.cs` | `BardResponseHash` | 应对轴绑定副本轴的内容哈希（委托 `TimelineScheduleHash`） |
| `BardResponseReader.cs` | `BardResponseReader` | `bard-response-v1` 严格 JSON 解析器（未知字段、越界与重叠均抛 `FormatException`） |

## 目录

| 目录 | 职责 |
|---|---|
| `Generated/` | `Facts.g.cs`：由 `acr/tools/AEAssist4.JobFacts.Codegen` 从 `facts.json` 自动生成，禁止手改 |

## 约束与失败模式

1. **依赖边界**：csproj 仅以 `Private=false` 引用 `AEAssist4.CombatRoutine.Contracts` 与 `AEAssist4.JobPack.Contracts`；禁止引用 Core、Simulation 或 Dalamud。
2. **无可变共享状态**：`BardJobPack` / `BardJobWorld` / `BardJobClient` 均为单例，跨帧状态只放 `BardGaugeModel`（每世界一实例）或 `BardProbeTracker`（每探针一实例）。
3. **探针格式**：行首、字段分隔与三态布尔走 ABI 的 `JobProbeLines`；诗人专属字段名与标签集中定义在 `BardProbeLines.cs`，改动字段名须同步更新 `docs/world-probe.md` 与 `tools/probe-report.ps1`。
4. **生成物同步**：`Generated/Facts.g.cs` 必须与 `facts.json` 逐行一致，改动源事实须重新导出并生成，门禁由 `AEAssist4.JobFacts.Codegen --verify` 校验。

## 验证

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
```
