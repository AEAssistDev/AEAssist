## MODIFIED Requirements

### Requirement: 阶段状态机与受控 C# 脚本边界
当 `schedule.phaseGraph` 存在时，`EncounterPhaseTracker` SHALL 随每帧同步推进阶段状态机，在同优先级下按声明顺序竞争转移边（FirstWins），并在同步点窗口内校准阶段时钟；`phase` 条件读取 `TimelinePhaseState`。状态机 SHALL 支持按当前帧已发布的 `CombatEvent` 批与实体快照求值阶段转移与校准点，包括：`AbilityCast` 的开始（`CastStarted` / 实体正在读条）与完成（`CastFinished`）时机、`VoiceLine` 的 `YellId`（`NpcYell`）匹配、`StatusChanged`（`StatusApplied` / `StatusRemoved` 与可选最低层数 `AuxiliaryValue`）、`ActorDespawn`（单个退场或 `AllCleared` 全部清除）、`Headmarker`、`Tether`（`Tether` / `TetherBroken`）、`MapEffect`、`DirectorUpdate` 与 `ActionTimeline`（`PlayActionTimeline`）。对全部计数型触发器，`Occurrence` SHALL 在当前阶段内每帧至多观测累加一次，离开或重入阶段时清零；稳态推进 SHALL 保持零托管分配。若阶段声明了 `ExpectedDurationMs` 且当前阶段已流逝时间超过该预期时长，状态机与验证/复盘诊断 SHALL 如实记录滞留或超时迹象，同时保持仅由真实转移边驱动阶段切换。

当文档声明了 `scripts[]` 时，宿主 SHALL 仅经白名单 `MetadataReference` 与 `TimelineScriptSecurityAnalyzer` 在加载期编译并校验 `.cs` 脚本，将其装入可回收 `TimelineScriptLoadContext`；每次回调包裹异常计数（连续 3 次或初始化 1 次异常跳闸）与单帧耗时检查（连续 5 帧 > 1.0ms 跳闸），熔断后仅停用脚本扩展，声明式时间轴与 ACR 照常运行；所有脚本输出经 `ITimelineScriptContext` 缓冲并在宿主按白名单校验后派发。

#### Scenario: 读条完成触发器区分开始与完成时机
- **WHEN** 阶段转移边使用 `AbilityCast` 且 `CastStage == TimelineCastStage.Finish`
- **THEN** 实体仅开始读条（`CastStarted`）时不触发该转移边，直到当前帧收到对应的 `CastFinished` 事件后才触发

#### Scenario: 计数型新触发器在阶段内按次计数并在切段后清零
- **WHEN** 阶段转移边使用 `Headmarker`、`MapEffect` 或 `StatusChanged` 且 `Occurrence == 2`，并在进入阶段后依次出现第 1 次与第 2 次匹配事件
- **THEN** 第 1 次出现时不转移，第 2 次出现时触发转移；进入新阶段或离开战斗复位后计数清零

#### Scenario: 阶段超过 ExpectedDurationMs 时记录诊断而不强行跳转
- **WHEN** 当前阶段声明了 `ExpectedDurationMs` 且滞留时间超过该值，但尚未满足任何转移边条件
- **THEN** 状态机不凭空强行切到下一阶段，并可在诊断或复盘中报告阶段超出预期时长

#### Scenario: 脚本异常触发熔断而不拖垮声明式时间轴
- **WHEN** 已加载的 C# 脚本在 `OnFrame` 中连续 3 帧抛出异常
- **THEN** 宿主记录告警并跳闸停用脚本扩展，声明式 `mitigationPlan` 与 `burstPlan` 以及 ACR 循环继续正常执行
