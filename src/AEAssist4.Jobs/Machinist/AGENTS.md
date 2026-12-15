# Machinist — 内置职业定义

由 `JobCatalog` 统一构造，模拟世界与探针状态按实例隔离。

## 直属类型

| 文件 | 顶层类型 | 职责 |
|---|---|---|
| `MachinistJobDefinition.cs` | `MachinistJobDefinition` | `IJobDefinition` 入口：`Id`、`Job`、`GaugeKind`、`FactsHash`（转 `MachinistJobFacts.FactsHash`）、`World`、`Client` |
| `MachinistJobWorld.cs` | `MachinistJobWorld` | `IJobWorld`：动作表、药水、时间口径、量谱规则与缩放 |
| `MachinistJobClient.cs` | `MachinistJobClient` | `IJobClient`：读取真机量谱为 `JobGaugePayload`（`SchemaVersion = 1`）；`GaugeBounds`、`StatsDebugFields` 为空，`TryReadTimelineField` 恒返回 `false` |
| `MachinistActions.cs` | `MachinistActions` | 机工士 PvE `ActionCatalog`（23 条目）与升级替换判定 `Accepts` |
| `MachinistActionTable.cs` | `MachinistActionTable` | 机工动作表与等级过滤 |
| `MachinistActionSpecs.cs` | `MachinistActionSpecs` | 各动作的 `SimulatedActionSpec` 声明（复唱组、动画锁、充能） |
| `MachinistGaugeModel.cs` | `MachinistGaugeModel` | `JobGaugeModel` 实现：热量、电池与过热状态 |
| `MachinistJobFacts.cs` | `MachinistJobFacts` | 手写职业事实常量与 `FactsHash` / `ComputeFactsHash()` |
| `MachinistProbeTracker.cs` | `MachinistProbeTracker` | `WORLD` 行机工段（AoE 复盘），每探针一实例 |

## 约束与失败模式

1. 只依赖共享职业模型与战斗契约，不引用 Core、Simulation 或 Dalamud。
2. **无可变共享状态**：`MachinistJobDefinition` / `MachinistJobWorld` / `MachinistJobClient` 均为单例，跨帧状态只放 `MachinistGaugeModel` 或 `MachinistProbeTracker`。
3. **客户端空实现边界**：`TryReadTimelineField` 恒 `false`、`GaugeBounds` 与 `StatsDebugFields` 为空；扩展时间轴 `jobGauge` 或钳位诊断须在本包内实现，禁止在宿主侧添加机工分支。
4. **事实哈希同步**：修改 `MachinistJobFacts` 任意公开常量必须同步更新 `FactsHash`，由 `AcrTests` 的哈希一致性测试校验。
5. **探针行格式**：`WORLD` 行骨架统一走 ABI 的 `JobProbeLines`。

## 验证

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Debug/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor
```
