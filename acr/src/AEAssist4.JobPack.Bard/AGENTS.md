# JobPack Bard — 诗人职业内容

诗人这一个职业的全部内容：动作表、量谱模型、量谱规则与效果数据、职业事实、`WORLD` 行的诗人段、真机量谱载荷与钳位上界、时间轴 `jobGauge` 的字段解释。程序集名 `BardAI.jobpack`，产物落 `Output/<配置>/ACR/BardAI/BardAI.jobpack.dll`，与入口 `BardAI.dll` 同目录不同名——`JobPackCatalog` 按目录名找 `<目录名>.jobpack.dll`，改名或换目录等于让宿主看不到这个包。

入口 `BardJobPack` 由宿主 `Activator.CreateInstance` 造一个单例；本工程**没有任何 DI 注册**，也不要加。

## 文件与职责

| 文件 | 职责 |
|---|---|
| `BardJobPack.cs` | `IJobPack`：`Id`、`Job`、`GaugeKind`、`FactsHash`（转 `GeneratedFacts.FactsHash`）、`World`、`Client` |
| `BardJobWorld.cs` | `IJobWorld`：把动作表、药水、量谱规则、增伤与速率、威力/命中缩放、时间口径交给世界 |
| `BardJobClient.cs` | `IJobClient`：读真机量谱装成 `JobGaugePayload`、钳位上界、探针 tracker、时间轴字段、调试面板字段 |
| `BardActionTable.cs` | 诗人全部 `SimulatedActionSpec`（含复唱组、动画锁、充能、附加 GCD）与等级过滤 |
| `BardGaugeModel.cs` | `JobGaugeModel` 实现：歌、诗心、灵魂之声、尾声、军神加护与 Muse、诗心判定、复唱推进 |
| `BardGaugeFacts.cs` | 量谱的数值常量与 Muse 曲线（判定间隔、概率、灵魂之声每层、上限、时长） |
| `BardGaugeEffects.cs` | 量谱效果与规则表的组装 |
| `BardJobFacts.cs` | 手写事实入口：把 `GeneratedFacts` 转成世界与包要用的形状 |
| `BardProbeTracker.cs` | `WORLD` 行的诗人段（`gauge`/`songProc`/`muse`/`link` 等），每个探针一只 |
| `BardProbeLines.cs` | 诗人专属行的 token（`songProc`/`muse`/`link` 的字段名与 `songProc.source`、`link.soulSource` 标签）；ABI 只留职业中立骨架 |
| `NoopProbeTracker.cs` | 不需要诗人段时的空 tracker |
| `Generated/Facts.g.cs` | **生成物，不许手改**：由 `acr/tools/AEAssist4.JobFacts.Codegen` 从 `facts.json` 写出 |

## 禁止项

1. **不引宿主实现**：csproj 只许 `Private=false` 引 `AEAssist4.CombatRoutine.Contracts` 与 `AEAssist4.JobPack.Contracts`；不许引 `src/AEAssist4`、`test/AEAssist4.Simulation`、Dalamud。
2. **不许可变字段**：包、`BardJobWorld`、`BardJobClient` 都是单例，跨帧状态只能进 `BardGaugeModel`（每个世界一份）或 `BardProbeTracker`（每个探针一份）。在包上缓存“上一次的读数”会让多个世界/探针互相污染。
3. **不许自己发明 `WORLD` 行的骨架**：行首、字段分隔、三态布尔走 ABI 的 `JobProbeLines`；诗人段的 token（`songProc`/`muse`/`link` 的字段名与 `songProc.source`、`link.soulSource` 标签）**只能**写在 `BardProbeLines.cs`——它们是本包的格式，不再进契约。输出必须与旧实现逐字一致：`WorldProbeBardLinesTests` 与训练脚本都按这些 token 解析。
4. **不许手改 `Generated/Facts.g.cs`**：事实来自 `facts.json`，改完要重新生成并让 `FactsHash` 跟着变；门禁里 codegen 的 `--verify` 会逐行对。
5. **不许让宿主认识诗人**：所有诗人专属的读法（钳位字段名、时间轴字段名、调试面板键）都在本包回答，宿主只递 `IJobGaugeSource` 与 `JobGaugePayload`。

## 验证

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
```

只改数值（歌时长、判定概率、Muse 曲线）时，三套里最该看的是 Fidelity：它把模拟世界的读数与手写事实逐条对账。改 `WORLD` 行的字段名时，同批改 `docs/world-probe.md` 的表与 `tools/probe-report.ps1`。
