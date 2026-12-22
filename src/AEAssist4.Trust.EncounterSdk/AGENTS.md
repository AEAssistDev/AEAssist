# AEAssist4.Trust.EncounterSdk — 副本机制与流式 NPC 副本流程 SDK

独立 `net10.0` 纯库，仅引用 `AEAssist4.CombatRoutine.Contracts`（`Private=false`）与 `AEAssist4.Analyzers`。命名空间 `AEAssist4.Trust.EncounterSdk`（子命名空间 `Components` / `Flow` / `Packs`）。

## 边界与红线

1. **零宿主/零 Dalamud/零瞬移**：禁止引用 `AEAssist4` Core、`Dalamud`、`FFXIVClientStructs` 或暴露 `SetPos` 原语；移动与交互指令仅通过 `IDungeonFlowCommandSink` 表达逻辑意图。
2. **稳态热路径 0 B 堆分配**：`EncounterBlackboard`、`EncounterModule`、`EncounterStateMachine`、全部标准机制组件及 `ITrustMechanicSink` 载荷一律采用预分配定长数组、`InlineArray` 与值类型 `struct`/`ref struct`，`Update`/`Emit`/事件派发路径零分配。
3. **跨阶段黑板持久性**：`EncounterBlackboard` 跨越同一 Pull 全部阶段永久保留，仅在 `ResetRun()` 时清空；跨阶段组件覆写 `KeepOnPhaseChange => true` 并在转阶段收到 `OnPhaseChanged`。
4. **全仓分析器门禁**：严守 `AEAS0001`（无中文字面量）、`AEAS0008`（不裸用 `Stopwatch`/墙钟）、`AEAS0010`/`AEAS0011`（单线程无可变静态状态）；顶层类型必带中文 XML 注释。

## 目录结构

| 路径 | 职责 |
|---|---|
| 根目录 | 核心运行面：`SdkMath`、`PartyBitMask`、`EncounterBlackboard`（32 槽 `PersistedSpatialMarker` + `SortClockwiseAround` + 8×16B 序列 + 64 槽键值）、`EncounterActor`/`EncounterStatus`、`EncounterWorldView`、`EncounterEventArgs`、`SdkPayloads`、`ITrustMechanicSink`、`EncounterComponent`（24 类事件虚方法）、`EncounterStateMachine` / `EncounterStateMachineBuilder`、`EncounterModule`。 |
| `Components/` | 40+ 标准机制组件：`AoeComponents`、`DynamicAoeComponents`、`CooperativeComponents`、`TetherAndTowerComponents`、`KinematicsComponents`、`CombatAndPersistenceComponents`（含跨阶段 `PersistentObjectTracker`）。 |
| `Flow/` | 强类型流式 C# NPC 副本流程 SDK：`DungeonFlowAttribute`、`NpcRoleBehaviorProfile`（T/H/M/R/C 五职能矩阵）、`DungeonFlowNodes`（Pull/Interact/Boss/Transition/BranchGate）、`DungeonFlowGraph`/`IDungeonFlowBuilder`、`DungeonFlowRuntime`（`DungeonFlowBlackboard`/`DungeonFlowWorldView`/`IDungeonFlowCommandSink`/`DungeonFlowModule`）。 |
| `Packs/` | 剧本包元数据与确定性索引契约：`EncounterModuleAttribute`、`TrustPackIndex`/`TrustPackEntry`/`TrustEncounterIndexEntry`/`TrustFlowIndexEntry` 及源生成 `TrustPackIndexJsonContext`。 |

## 验证

```powershell
dotnet build src/AEAssist4.Trust.EncounterSdk -c Debug -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.Trust.TrustEncounterSdkTests
```
