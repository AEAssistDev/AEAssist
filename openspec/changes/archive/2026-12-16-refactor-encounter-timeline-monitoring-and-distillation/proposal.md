## Why

目前宿主时间轴运行时仅能以有限事件驱动阶段切换：生产帧源 `MemApiCombatFrameSnapshotSource` 只产出基础动作事件，阶段触发器缺少对读条完成、状态边沿、实体退场、头顶标点（Headmarker）、连线（Tether）、场地机关变化（MapEffect）、副本导演更新（DirectorUpdate）、动作时间轴（ActionTimeline）及 NPC Yell ID 的完整契约表达与可观测采集接线；同时，副本阶段缺少可选的期望持续时间约束，离线蒸馏与 L2/L5 校验也尚未将多信号特征与持续时间异常纳入验证闭环。

## What Changes

- **扩展 Contracts 公共契约（Wave 1）**：
  - 在 `CombatEventKind` 追加 `CastFinished`、`Headmarker`、`Tether`、`TetherBroken`、`MapEffect`、`DirectorUpdate`、`PlayActionTimeline`、`EventObjectState`、`EventObjectAnimation`、`NpcYell`（保留既有枚举值 `0..6`），并在 `CombatEvent` 尾端追加可选 `AuxiliaryValue = 0`。
  - 在 `TimelinePhaseGraph` 新增 `TimelineCastStage`（`Start`/`Finish`），扩展 `TimelinePhaseTriggerKind`（追加 `StatusChanged`、`ActorDespawn`、`Headmarker`、`Tether`、`MapEffect`、`DirectorUpdate`、`ActionTimeline`），扩展 `AbilityCast`/`VoiceLine` 与新触发器工厂方法，并为 `TimelinePhase` 增加 `ExpectedDurationMs`（非空时须 `> 0`）。
  - 更新 `TimelineScheduleReader` 与 `TimelineScheduleHash`，支持新字段解析并确保未启用新字段的旧副本轴文档哈希 100% 向后兼容。
- **接入宿主运行时实时监测与阶段追踪（Wave 2A）**：
  - 在 `Framework/MemApi/` 为新增网络/游戏事件建立受控采集通道与帧快照投影，按现有单线程/环形缓冲边界发布到 `CombatEventBatch`。
  - 在 `EncounterPhaseTracker` 实现新触发器求值、读条完成匹配、`ActorDespawn`（含 `allCleared`）、状态层数与 `VoiceLine.YellId` 匹配，以及基于 `ExpectedDurationMs` 的阶段滞留告警/超时诊断。
- **更新离线蒸馏、模拟器与 L1–L5 校验工具（Wave 2B/2C）**：
  - 扩展 `MultiLogPhaseAnalyzer` 序列化与阶段结构分析，支持读取/蒸馏新触发信号及 `ExpectedDurationMs`。
  - 扩展 `TimelineL2Validator`、`TimelineL5Simulator`、`EncounterReplay` 与 `SimulatedCombatWorld` 对新触发器与期望持续时间的校验与回放。
- **同步契约文档与 OpenSpec 行为规范**：明确新信号仅在对应运行时采集源实际接线并发布到当前帧时才视为已支持的可观测事实；未接线的环境或信号保持 `Unknown`/未支持诊断。

## Non-goals

- 不在本变更中重写所有现存副本轴或职业策略 JSON 文件；现有纯段轴与旧版阶段图必须保持完全兼容且哈希不变。
- 不将 `GameLog` 文本正则解析伪装为结构化网络事件源；仅接受结构化内存/包钩子（`IGameInteropProvider` / 游戏内存结构）与可复现日志事件。
- 不修改 `AEAssist4.Loader` 与 `CoreEntry` 反射边界，不引入新的第三方运行时依赖。
- 不把离线模拟或历史日志回放通过表述为真机实战验收；真机事件钩子仍须通过实机或诊断 RPC 采样复核。

## Capabilities

### New Capabilities
- 无。本变更聚焦既有副本时间轴与触发时间轴的观测能力、阶段图语义及验证闭环扩展。

### Modified Capabilities
- `combat-routine-encounter-timeline`：扩展副本轴阶段期望持续时间与阶段触发器种类，并细化“机制事实只在存在可用观测来源时作为运行时事实”对新增事件信号（`CastFinished`、`StatusChanged`、`ActorDespawn`、`Headmarker`、`Tether`、`MapEffect`、`DirectorUpdate`、`ActionTimeline`、`NpcYell`）的绑定与可观测性约束。
- `combat-routine-trigger-timeline`：扩展阶段状态机推进对新触发器、读条完成时机、`ExpectedDurationMs` 异常监测及新增 `CombatEventKind` 事件源的运行与验证行为。

## Impact

- **Contracts ABI（Wave 1）**：`src/AEAssist4.CombatRoutine.Contracts/CombatFrame/Events.cs`、`src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelinePhaseGraph.cs`、`TimelineScheduleReader.cs`、`TimelineScheduleHash.cs`、`docs/contracts/fight-schedule.md`、`src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`、`test/AEAssist4.CombatRoutine.Tests/Contracts/TimelineDocumentValidatorTests.cs`。
- **宿主运行时与 MemApi（Wave 2A）**：`src/AEAssist4/Framework/MemApi/`、`src/AEAssist4/Framework/MemApiInterface/`、`src/AEAssist4/Modules/CombatRoutine/Timeline/EncounterPhaseTracker.cs` 及对应宿主测试。
- **离线蒸馏、模拟器与校验器（Wave 2B/2C）**：`test/AEAssist4.Simulation/`、`acr/tools/AEAssist4.Timeline.Validator/Generation/Encounter/`、`acr/tools/AEAssist4.Timeline.Validator/Validation/` 及对应测试。
- **兼容性**：`CombatEvent`、`AbilityCast`、`VoiceLine` 均采用尾部可选参数/枚举追加；`TimelineScheduleHash` 仅在非默认字段存在时追加指纹，保障已发布 `_baseline` 副本轴与应对轴哈希零变化。
