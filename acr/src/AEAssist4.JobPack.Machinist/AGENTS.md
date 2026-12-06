# AEAssist4.JobPack.Machinist — 机工士职业包

机工士职业内容包：动作表、量谱模型、手写事实、真机量谱载荷与 `WORLD` 行 AoE 复盘段。程序集名 `MachinistAI.jobpack`，产物落 `Output/<配置>/ACR/MachinistAI/MachinistAI.jobpack.dll`（与入口 `MachinistAI.dll` 同目录，`JobPackCatalog` 按 `<目录名>.jobpack.dll` 发现）。

入口 `MachinistJobPack` 由宿主经 `Activator.CreateInstance` 实例化为单例；无 DI 注册，无 codegen 生成物。事实常量集中在 `MachinistJobFacts`，其 `FactsHash` 必须等于 `ComputeFactsHash()` 输出。

## 直属类型

| 文件 | 顶层类型 | 职责 |
|---|---|---|
| `MachinistJobPack.cs` | `MachinistJobPack` | `IJobPack` 入口：`Id`、`Job`、`GaugeKind`、`FactsHash`（转 `MachinistJobFacts.FactsHash`）、`World`、`Client` |
| `MachinistJobWorld.cs` | `MachinistJobWorld` | `IJobWorld`：动作表、药水、时间口径、量谱规则与缩放 |
| `MachinistJobClient.cs` | `MachinistJobClient` | `IJobClient`：读取真机量谱为 `JobGaugePayload`（`SchemaVersion = 1`）；`GaugeBounds`、`StatsDebugFields` 为空，`TryReadTimelineField` 恒返回 `false` |
| `MachinistActionTable.cs` | `MachinistActionTable` | 机工动作表与等级过滤 |
| `MachinistActionSpecs.cs` | `MachinistActionSpecs` | 各动作的 `SimulatedActionSpec` 声明（复唱组、动画锁、充能） |
| `MachinistGaugeModel.cs` | `MachinistGaugeModel` | `JobGaugeModel` 实现：热量、电池与过热状态 |
| `MachinistJobFacts.cs` | `MachinistJobFacts` | 手写职业事实常量与 `FactsHash` / `ComputeFactsHash()` |
| `MachinistProbeTracker.cs` | `MachinistProbeTracker` | `WORLD` 行机工段（AoE 复盘），每探针一实例 |

## 约束与失败模式

1. **依赖边界**：csproj 仅以 `Private=false` 引用 `AEAssist4.CombatRoutine.Contracts` 与 `AEAssist4.JobPack.Contracts`；禁止引用 Core、Simulation 或 Dalamud。
2. **无可变共享状态**：`MachinistJobPack` / `MachinistJobWorld` / `MachinistJobClient` 均为单例，跨帧状态只放 `MachinistGaugeModel` 或 `MachinistProbeTracker`。
3. **客户端空实现边界**：`TryReadTimelineField` 恒 `false`、`GaugeBounds` 与 `StatsDebugFields` 为空；扩展时间轴 `jobGauge` 或钳位诊断须在本包内实现，禁止在宿主侧添加机工分支。
4. **事实哈希同步**：修改 `MachinistJobFacts` 任意公开常量必须同步更新 `FactsHash`，由 Fidelity 的 `FactsReconciliationTests` 校验。
5. **探针行格式**：`WORLD` 行骨架统一走 ABI 的 `JobProbeLines`。

## 验证

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
```
