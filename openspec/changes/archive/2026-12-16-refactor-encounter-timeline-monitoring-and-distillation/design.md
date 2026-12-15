## Context

- 动机、范围与 Non-goals 见 [proposal.md](proposal.md)；行为承诺见本变更的两份 delta spec。
- 当前宿主战斗事件定义在 `src/AEAssist4.CombatRoutine.Contracts/CombatFrame/Events.cs:5-62`，`CombatEventKind` 仅包含 `0..6`（`RequestAccepted`、`ActionEffect`、`CastStarted`、`CastCancelled`、`ActionRejected`、`StatusApplied`、`StatusRemoved`），`CombatEvent` 无附加参数字段（不能直接携带 `StatusApplied` 层数、`MapEffect` 索引或 `DirectorUpdate` 参数）。
- 阶段触发器定义在 `src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelinePhaseGraph.cs:16-68`，`TimelinePhaseTriggerKind` 仅涵盖 `0..9`；`AbilityCast` 只表示开始读条（`EncounterPhaseTracker.cs:399` 将其固定映射为 `CombatEventKind.CastStarted`），`VoiceLine` 仅接受字符串 `Text`（无 `YellId`），且缺乏 `StatusChanged`、`ActorDespawn`、`Headmarker`、`Tether`、`MapEffect`、`DirectorUpdate`、`ActionTimeline` 与阶段 `ExpectedDurationMs`。
- `TimelineScheduleReader`（`TimelineScheduleReader.cs:355-597`）与 `TimelineScheduleHash`（`TimelineScheduleHash.cs:55-180`）被 Core、Simulation 与 `AEAssist4.Timeline.Validator` 共享；`TimelineDocumentValidator`（`TimelineDocumentValidator.cs:218,232`）直接委托 `TimelineScheduleReader.Read` 校验 `schedule` 段，并对 `"event"` 条件按 `byte` 校验 `eventKind`（`TimelineDocumentValidator.cs:782`）。
- 现行 `EncounterPhaseTracker`（`EncounterPhaseTracker.cs:232-334`）对 `VoiceLine` 恒返回 `false`，对未知触发器种类返回 `false`；离线序列化 `MultiLogPhaseAnalyzer.Serialization.cs:239-307` 与 `TimelineL2Validator.BuildTriggerIdentityKey`（`TimelineL2Validator.cs:278-300`）只处理既有 `0..9` 触发器种类；`SimulatedCombatWorld.Schedule.cs:956-1042` 只评估部分触发器。

## Goals / Non-Goals

**Goals:**
- 在 `AEAssist4.CombatRoutine.Contracts` 冻结向后兼容的公共事件与阶段触发器契约，保证旧副本轴 JSON 与既有 `TimelineScheduleHash` 零破坏。
- 为每个新增的运行时触发信号提供结构化采集接缝，并保证无可用采集源时诚实降级为未支持/`Unknown`，不伪造命中。
- 让离线蒸馏（`MultiLogPhaseAnalyzer`）、序列化与 L2/L5/Replay 校验能够表达并检验新触发器与阶段 `ExpectedDurationMs`。

**Non-Goals:**
- 不在本变更中迁移或重写存量 `_baseline` 副本轴（已发布轴必须继续使用原哈希）。
- 不允许 `AEAssist4.CombatRoutine.Contracts` 引用 Core、`Dalamud` 或 `FFXIVClientStructs`。
- 不在未具备实机钩子验证前提下，把模拟世界伪造事件充当真机观测证据。

## Decisions

1. **尾部可选参数与枚举追加保持 ABI/源码双兼容（Wave 1）**：
   - 在 `CombatEventKind : byte` 保留 `0..6` 不变，依次追加 `CastFinished = 7` 至 `NpcYell = 16`（`Events.cs:21-40`）；在 `CombatEvent` 尾端追加 `uint AuxiliaryValue = 0`（`Events.cs:62`），使所有既有 6/7/8 实参调用点无需修改即可编译。
   - 为 `TimelinePhaseTrigger.AbilityCast` 尾部追加 `TimelineCastStage stage = TimelineCastStage.Start`；为 `TimelinePhaseTrigger.VoiceLine(string? text = null, uint? yellId = null)` 提供空默认值并校验至少提供非空 `text` 或正 `yellId`（`TimelinePhaseGraph.cs`）。
2. **`TimelineScheduleHash` 按需追加指纹字段（Wave 1）**：
   - `TimelineScheduleHash.Of`（`TimelineScheduleHash.cs:65-66,153-155,169-170`）仅在 `phase.ExpectedDurationMs is not null`、`CastStage != TimelineCastStage.Start`、`VoiceLine.YellId is not null` 或使用了 `10..16` 新触发器种类时才追加对应片段。因此，所有既有的纯段轴与原有阶段图计算出的 16 位 hex 哈希保持逐字节一致。
3. **新增触发器使用强类型专用属性而非重载字段（Wave 1）**：
   - 在 `TimelinePhaseTrigger` 上分别为 `StatusChanged`（`StatusId`/`StatusGained`/`MinStacks`）、`ActorDespawn`（`NameId`/`EntityDataId`/`AllCleared`）、`Headmarker`（`IconId`）、`Tether`（`TetherId`/`Active`）、`MapEffect`（`MapIndex`/`MapState`）、`DirectorUpdate`（`DirectorUpdateId`/`DirectorParam1`）与 `ActionTimeline`（`ActionTimelineId`）提供独立只读属性，并在 `Describe()` 与 `TimelineScheduleHash` 中确定性输出，避免不同信号复用同一字段引发歧义。
4. **运行时采集与阶段求值按职责拆分为互斥边界（Wave 2）**：
   - **Wave 2A（宿主 `MemApi` + `EncounterPhaseTracker`）**：仅操作 `src/AEAssist4/Framework/MemApi*` 与 `src/AEAssist4/Modules/CombatRoutine/Timeline/EncounterPhaseTracker.cs` 及宿主测试；将游戏回调/对象边沿通过有界环形通道安全搬运至框架线程 `CombatEventBatch`，在 `EncounterPhaseTracker` 按 `TransitionCount` / `Occurrence` 与 `ExpectedDurationMs` 求值并保留零堆分配热路径。
   - **Wave 2B（离线仿真与校验 `Simulation` + `Validator/Validation`）**：仅操作 `test/AEAssist4.Simulation/` 与 `acr/tools/AEAssist4.Timeline.Validator/Validation/` 及对应测试；扩展 `SimulatedCombatWorld` 事件产出与 `TimelineL2Validator`/`TimelineL5Simulator`/`EncounterReplay`。
   - **Wave 2C（蒸馏与序列化 `Validator/Generation`）**：仅操作 `acr/tools/AEAssist4.Timeline.Validator/Generation/` 及对应测试；更新 `MultiLogPhaseAnalyzer` 序列化、FFLogs 采样/归一化与阶段切分/持续时间估算。
5. **诚实可观测性门禁**：
   - 当某运行环境（如无头模拟器未注入 `MapEffect` 或真机某钩子被安全保护禁用）无法提供对应事件源时，L1–L5 能力检查与审计报告必须明确标记该信号缺失实时来源，阶段触发器不得退化为按时间猜跳。

## Risks / Trade-offs

- [新增游戏内存/函数钩子在游戏版本更新后失效] → 通过 `NativeCaptureMemory.IsExecutable` 与结构大小前置校验（参考 `MemApiEnemyActionEffects.cs:41-44`）在初始化期安全降级并记录告警，不崩溃游戏进程。
- [高频事件（如 `StatusApplied`、`PlayActionTimeline`）冲击帧事件容量或 GC] → `MemApi` 端采用有界队列与去重/按需订阅，`EncounterPhaseTracker` 沿用固定数组缓存（参考 `EncounterPhaseTracker.cs:29-35`）保持稳态零分配。
- [阶段 `ExpectedDurationMs` 在快杀/慢杀下产生误报] → `ExpectedDurationMs` 仅作为期望时长约束与诊断/L2 校验参考，不强制强行切段（仍以真实 `transitions` 为准），避免错杀正常慢速打法。
- [跨半边（宿主 vs ACR 工具）同步修改引发合并冲突] → 通过 Wave 1 冻结 `Contracts` 后，Wave 2 按严格互斥目录所有权并行推进。

## Migration Plan

1. **Wave 1**：完成 `Contracts` 类型、Reader、Hash、契约文档与 `TimelineDocumentValidatorTests`，验证 `Contracts` 与宿主测试工程 0 Error / 0 Warning 后冻结 ABI。
2. **Wave 2（并行）**：分派 Wave 2A（宿主运行时/MemApi）、Wave 2B（模拟器与 L1–L5 校验）、Wave 2C（蒸馏与序列化），各自在互斥边界内实现并跑定点单测。
3. **Wave 3（独立验收）**：由未参与编码的独立子 Agent 按 `docs/conventions/agent-workflow.md` 核查契约、分析器、文档链（`check-agents-chains.ps1`）及全量回归，给出 `PASS`/`FAIL` 裁决。
