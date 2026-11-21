# JobPack Machinist — 机工职业内容

机工士这一个职业的全部内容：动作表、量谱模型、手写职业事实、`WORLD` 行的群攻复盘段、真机量谱载荷。程序集名 `MachinistAI.jobpack`，产物落 `Output/<配置>/ACR/MachinistAI/MachinistAI.jobpack.dll`，与入口 `MachinistAI.dll` 同目录不同名——`JobPackCatalog` 按目录名找 `<目录名>.jobpack.dll`。

入口 `MachinistJobPack` 由宿主 `Activator.CreateInstance` 造一个单例；本工程没有 DI 注册。机工没有 codegen 生成物：事实是手写的，`MachinistJobFacts.ComputeFactsHash()` 对 public 常量算 SHA-256，当前哈希 `76558d5263937a2e6f091ece6d2178f703190627dfa0ec99977d063a6c472319`。

## 文件与职责

| 文件 | 职责 |
|---|---|
| `MachinistJobPack.cs` | `IJobPack`：`Id`、`Job`、`GaugeKind`、`FactsHash`（转 `MachinistJobFacts.FactsHash`）、`World`、`Client` |
| `MachinistJobWorld.cs` | `IJobWorld`：动作表、药水、时间口径、量谱规则与缩放（机工没有增伤/速率表时返回空） |
| `MachinistJobClient.cs` | `IJobClient`：读真机量谱装成 `JobGaugePayload`；钳位、时间轴字段、调试字段都是空实现（过渡桩） |
| `MachinistActionTable.cs` | 机工动作表与等级过滤 |
| `MachinistActionSpecs.cs` | 单个动作的 `SimulatedActionSpec` 声明（复唱组、动画锁、充能） |
| `MachinistGaugeModel.cs` | `JobGaugeModel` 实现：热量、电池与过热 |
| `MachinistJobFacts.cs` | 手写事实与哈希：常量改一个字节，哈希就变 |
| `MachinistProbeTracker.cs` | `WORLD` 行的机工段（群攻复盘），每个探针一只 |
| `NoopProbeTracker.cs` | 不需要机工段时的空 tracker |

## 禁止项

1. **不引宿主实现**：csproj 只许 `Private=false` 引 `AEAssist4.CombatRoutine.Contracts` 与 `AEAssist4.JobPack.Contracts`；不许引 `src/AEAssist4`、`test/AEAssist4.Simulation`、Dalamud。
2. **不许可变字段**：包、`MachinistJobWorld`、`MachinistJobClient` 都是单例，跨帧状态只能进 `MachinistGaugeModel`（每个世界一份）或 `MachinistProbeTracker`（每个探针一份）。
3. **不许把过渡桩当契约**：`TryReadTimelineField` 恒 `false`、`GaugeBounds` 与 `StatsDebugFields` 为空是现在的真实状态；要用时间轴 `jobGauge` 或钳位诊断，得先在这里实现，别在宿主侧加机工分支。
4. **不许手改事实哈希**：改 `MachinistJobFacts` 的常量的同批要重算 `FactsHash`，否则抓包 profile 的对账会在加载时报 factsHash 不匹配。
5. **不许自己拼 `WORLD` 行**：一律走 `JobProbeLines`。

## 验证

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
```

门禁里 `FactsReconciliationTests` 会逐个包核对 `FactsHash` 与它自己的事实是否一致；改常量后跑 Fidelity 就能看到。
