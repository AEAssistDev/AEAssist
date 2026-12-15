## Wave 1: Contracts 公共契约、Reader、Hash 与契约单测（本阶段已完成）

- **主 Agent 统筹点**：Wave 1 完成后必须确认 `AEAssist4.CombatRoutine.Contracts` 与 `AEAssist4.CombatRoutine.Tests` 均为 0 Error / 0 Warning、现有测试与新增契约单测全部通过，并冻结 Contracts 公共接口面，再并行派发 Wave 2。
- **子 Agent 互斥文件范围**：
  - `openspec/changes/refactor-encounter-timeline-monitoring-and-distillation/`
  - `docs/contracts/fight-schedule.md`
  - `src/AEAssist4.CombatRoutine.Contracts/CombatFrame/Events.cs`
  - `src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelinePhaseGraph.cs`
  - `src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineScheduleReader.cs`
  - `src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineScheduleHash.cs`
  - `src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineDocumentValidator.cs`
  - `src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`
  - `test/AEAssist4.CombatRoutine.Tests/Contracts/TimelineDocumentValidatorTests.cs`
  - `artifacts/handoff/wave1.md`
- **独立验收命令**：
  - `dotnet build src/AEAssist4.CombatRoutine.Contracts -c Debug -p:Platform=x64`
  - `dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64`
  - `dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.TimelineDocumentValidatorTests`
- **独立验收门禁（PASS）**：0 Error / 0 Warning（含 `AEAS0001`–`AEAS0011`）；`TimelineDocumentValidatorTests` 全部用例通过且无跳过；既有 `TimelineScheduleHash` 回归用例与新增触发器/`expectedDurationMs` 往返及拒绝用例全绿。

- [x] 1.1 扩展 `CombatEventKind`（`CastFinished`..`NpcYell`）与 `CombatEvent.AuxiliaryValue`；扩展 `TimelinePhaseTriggerKind`（`StatusChanged`..`ActionTimeline`）、`TimelineCastStage`、`TimelinePhaseTrigger` 工厂与 `TimelinePhase.ExpectedDurationMs`。验证：`dotnet build src/AEAssist4.CombatRoutine.Contracts -c Debug -p:Platform=x64` 0 Error / 0 Warning。
- [x] 1.2 更新 `TimelineScheduleReader`、`TimelineScheduleHash`（保持既有文档哈希 100% 不变）、`docs/contracts/fight-schedule.md` 与 `src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`，并在 `TimelineDocumentValidatorTests` 补全往返、拒绝与哈希向后兼容测试。验证：`TimelineDocumentValidatorTests` 43/43 通过。
- [x] 1.3 创建 OpenSpec 提案 `openspec/changes/refactor-encounter-timeline-monitoring-and-distillation/`（`proposal.md`、`design.md`、`tasks.md` 及两份 delta specs）。

---

## Wave 2A: 宿主 MemApi 事件采集与 EncounterPhaseTracker 运行时求值

- **主 Agent 统筹点**：Wave 1 冻结后与 Wave 2B/2C 并行派发；若发现需要新增公共 Contracts 成员，须立即暂停并上报主 Agent。
- **子 Agent 互斥文件范围**：
  - `src/AEAssist4/Framework/MemApiInterface/`（相关接口或快照源能力描述）
  - `src/AEAssist4/Framework/MemApi/`（`MemApiCombatFrameSnapshotSource.cs`、新增/更新事件钩子适配器及 `AGENTS.md`）
  - `src/AEAssist4/Modules/CombatRoutine/Timeline/EncounterPhaseTracker.cs`
  - `src/AEAssist4/Modules/CombatRoutine/Timeline/TimelineFightRecapTracker.cs`（如记录阶段滞留/超时或新事件诊断）
  - `test/AEAssist4.CombatRoutine.Tests/Hosting/EncounterPhaseTrackerAndConditionsTests.cs`
  - `artifacts/handoff/wave2a.md`
- **独立验收命令**：
  - `dotnet build src/AEAssist4 -c Debug -p:Platform=x64`
  - `dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64`
  - `dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -class AEAssist4.CombatRoutine.Tests.EncounterPhaseTrackerAndConditionsTests`
- **独立验收门禁（PASS）**：0 Error / 0 Warning；`MemApi` 钩子具备结构校验与安全降级；`EncounterPhaseTracker.Tick` 对全部新触发器求值正确且稳态零堆分配；`EncounterPhaseTrackerAndConditionsTests` 全绿。

- [x] 2A.1 在 `Framework/MemApi/` 接入 `CastFinished`、`StatusApplied`/`StatusRemoved`（含层数 `AuxiliaryValue`）、`Headmarker`、`Tether`/`TetherBroken`、`MapEffect`、`DirectorUpdate`、`PlayActionTimeline`、`EventObjectState`/`EventObjectAnimation` 与 `NpcYell` 的受控采集与帧事件批发布。
- [x] 2A.2 在 `EncounterPhaseTracker` 实现新 `TimelinePhaseTriggerKind`（`StatusChanged`、`ActorDespawn` 含 `AllCleared`、`Headmarker`、`Tether`、`MapEffect`、`DirectorUpdate`、`ActionTimeline`）、`AbilityCast.CastStage == Finish`、`VoiceLine.YellId` 及 `ExpectedDurationMs` 阶段期望时长监测。
- [x] 2A.3 在 `EncounterPhaseTrackerAndConditionsTests` 补充每类新触发器、次数计数、阶段期望时长与缺失事件源降级的行为测试。

---

## Wave 2B: 离线模拟器与 L1–L5 / Replay 校验器适配

- **主 Agent 统筹点**：与 Wave 2A/2C 并行；严禁修改 `src/AEAssist4.CombatRoutine.Contracts/` 与 `src/AEAssist4/`。
- **子 Agent 互斥文件范围**：
  - `test/AEAssist4.Simulation/`
  - `test/AEAssist4.CombatRoutine.Tests/SimulatedCombatWorldTimelineTests.cs`（如需扩展模拟事件注入测试）
  - `acr/tools/AEAssist4.Timeline.Validator/Validation/`
  - `acr/test/AEAssist4.CombatRoutine.AcrTests/Timeline/TimelineFiveLevelValidationTests.cs`
  - `artifacts/handoff/wave2b.md`
- **独立验收命令**：
  - `dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64`
  - `dotnet build acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64`
  - `dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -class "*Timeline*"`
  - `dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Debug/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class "*TimelineFiveLevelValidationTests"`
- **独立验收门禁（PASS）**：0 Error / 0 Warning；`TimelineL2Validator.BuildTriggerIdentityKey`、`TimelineL5Simulator`、`EncounterReplay` 与 `SimulatedCombatWorld` 支持全部新触发器种类与 `ExpectedDurationMs` 校验；无可用观测源时 L2/能力审计明确报告缺失采集源。

- [x] 2B.1 更新 `SimulatedCombatWorld.Schedule.cs` 与事件注射面，支持新 `TimelinePhaseTriggerKind` 与 `CombatEventKind` 的确定性仿真推进。
- [x] 2B.2 更新 `TimelineL2Validator`、`TimelineL5Simulator` 与 `EncounterReplay`，补全全部新触发器标识生成、同步点重叠校验、期望时长异常校验及回放投影。
- [x] 2B.3 补充 `TimelineFiveLevelValidationTests` 与模拟器回归用例，覆盖新触发器 L2/L5 校验与缺源告警路径。

---

## Wave 2C: 副本轴蒸馏与序列化（MultiLogPhaseAnalyzer）扩展

- **主 Agent 统筹点**：与 Wave 2A/2B 并行；仅操作 `Generation/Encounter/` 及其直接测试。
- **子 Agent 互斥文件范围**：
  - `acr/tools/AEAssist4.Timeline.Validator/Generation/Encounter/`
  - `acr/test/AEAssist4.CombatRoutine.AcrTests/Timeline/EncounterGeneratorTests.cs`
  - `acr/test/AEAssist4.CombatRoutine.AcrTests/Timeline/EncounterComposeTests.cs`
  - `artifacts/handoff/wave2c.md`
- **独立验收命令**：
  - `dotnet build acr/tools/AEAssist4.Timeline.Validator -c Debug -p:Platform=x64`
  - `dotnet build acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64`
  - `dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Debug/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor -class "*EncounterGeneratorTests" -class "*EncounterComposeTests"`
- **独立验收门禁（PASS）**：0 Error / 0 Warning；`MultiLogPhaseAnalyzer.Serialization` 支持所有 `TimelinePhaseTriggerKind`（`0..16`）、`CastStage`、`VoiceLine.YellId` 与 `ExpectedDurationMs` 往返序列化；既有生成轴测试 100% 通过且旧轴哈希不变。

- [x] 2C.1 扩展 `MultiLogPhaseAnalyzer.Serialization.cs` 的 `WriteTrigger` 与阶段 `expectedDurationMs` 序列化。
- [x] 2C.2 扩展多日志采样、归一化与阶段切分分析（`FflogsEncounterSampler` / `MultiLogPhaseAnalyzer.PhaseGraph` 等），支持从可用日志事件蒸馏阶段期望持续时间与扩展边界触发器。
- [x] 2C.3 在 `EncounterGeneratorTests` / `EncounterComposeTests` 增加新触发器与 `expectedDurationMs` 往返与蒸馏单测。

---

## Wave 3: 独立验收与收尾门禁

- **主 Agent 统筹点**：Wave 2A/2B/2C 全部回报完成后，派发**未参与 Wave 1/2 编码的独立子 Agent** 执行全量审计与独立回归，输出 `PASS` 或 `FAIL`。
- **子 Agent 互斥文件范围**：只读审计全部受影响文件；仅可写入 `artifacts/handoff/wave3-verify.md`（若 FAIL 则由主 Agent 派发对应波次修复后再复验）。
- **独立验收命令**：
  - `powershell -NoProfile -ExecutionPolicy Bypass -File docs/conventions/check-agents-chains.ps1`
  - `powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope all -Fast`
  - `powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Full`（按需终验）
- **独立验收门禁（PASS）**：
  - 宿主与 ACR 均 0 Error / 0 Warning（含 `AEAS0001`–`AEAS0011` 与 `Directory.Build.props` 错误级规则）；
  - `check-agents-chains.ps1` 退出码为 0；
  - 受影响测试全绿、无跳过/降级断言；
  - 既有 `_baseline` 副本轴 `TimelineScheduleHash` 未发生非预期变化；
  - OpenSpec 行为契约与实际可观测性边界一致（不虚报未接线信号）。

- [x] 3.1 独立验收子 Agent 执行契约核对、文档链体积检查（`check-agents-chains.ps1`）及宿主/ACR 全量测试复跑，出具 `PASS`/`FAIL` 结论。
