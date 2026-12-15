## Why

旧版职业应对轴（`.job.json`）采用声明式 JSON 行为树（`sequence`/`parallel`/`wait`/`delay`/`loop`/`action`/`scope`/`confirmed`、`mitigationPlan`、`burstPlan`、`rules`、`variables`）并辅以 `ITimelineScript` 自由回调钩子。这种双轨结构存在三类结构性问题：

1. **表达力与可读性割裂**：简单的时间点减伤与爆发窗需要展开为深层嵌套 JSON 节点树，复杂帧内状态判断（如小队血量方差、Boss 状态剩余时间）又不得不退回 `ITimelineScript.OnFrame` 写状态机。
2. **静态可分析性不足**：旧版 `ITimelineScript` 允许任意动态字符串调用命令与变量，且缺乏受控注册结构，导致 L1–L5 工具无法在编译期确定性提取策略意图、源码行范围与动作副作用，也难以在 Gantt 面板上做源码级联调试。
3. **阶段语义未作为一等结构**：机制响应散落在 `phase` 条件节点中，缺乏显式的阶段声明（`Phases`）、机制语义锚点（`OnMechanic`）与阶段本地爆发窗（`AllowBurstWindow`/`HoldBurstWindow`）投影能力。

因此，本变更将职业应对轴统一重构为**阶段感知的受控 C# 脚本**（`ITimelineJobScript` + `ITimelineJobPlan` + `ITimelineJobContext`）：`.job.json` 收敛为只含元数据与 `scripts[]` 的轻量清单，全部策略注册在 `Configure(ITimelineJobPlan)` 中以受控静态可分析形态声明，由运行时按阶段事件与每帧监听直接驱动，并彻底移除旧版 JSON 行为树解释器与双轴下沉管线。

## What Changes

- **Contracts ABI 替换**：以 `ITimelineJobScript`、`ITimelineJobPlan`、`ITimelineJobContext`、`ITimelineWatchBuilder`、`ITimelineCommandConfirmBuilder`、`TimelineFrameQuery`、`TimelineAnchor`、`TimelineStatusScope`、`TimelineActionCallback` 与 `TimelinePollingCallback` 替换旧 `ITimelineScript` / `ITimelineScriptContext`（不做兼容保留）。
- **`.job.json` 瘦身**：`TimelineDocumentValidator` 将宿主顶层白名单收敛为 `schemaVersion`、`kind`、`id`、`title`、`territoryId`、`acrId`、`encounterId`、`encounterHash`、`scripts`、`evidence`、`unresolved`；职业文档强制要求非空 `acrId`、`encounterId`、16 位小写十六进制 `encounterHash` 与非空 `scripts[]`，移除旧行为树/`variables`/`rules`/`mitigationPlan`/`burstPlan`/内联 `schedule` 校验，保持 `encounter` 文档校验完整。
- **确定性脚本静态分析与计划提取**：升级 `TimelineScriptSecurityAnalyzer` 至 `sec-v5`；新增 `TimelineScriptShapeAnalyzer`（`TLSC001`–`TLSC004`），约束 `Configure` 仅包含基于 `plan` 的平坦注册语句、所有监听链必须以终端动作收尾、回调必须为程序集内方法组、标识符必须为编译期非空常量字符串，并传递提取每个处理函数的源码范围与副作用（命令/参数/变更/热键/读事实/读写标志与整数/爆发控制），通过 `{hash}.meta.json` 持久化缓存。新增 `TimelineCompiledJobPlan` 与 `TimelineScriptPlanExtractor` 完成阶段校验、机制解析与阶段本地爆发窗向参考战斗时间的 BFS 投影。
- **运行时与离线验证统一**：宿主执行器、L1–L5 校验器、ACR 生成器与 Gantt 调试工具迁移至 `TimelineCompiledJobPlan`，移除旧行为树解释器（`TimelineInterpreter`、`TimelineJsonReader`、`TimelineJobLowering` 等）。

## Non-goals

- 不保留旧版 JSON 行为树（`root`/`variables`/`rules`/`mitigationPlan`/`burstPlan`）或 `ITimelineScript` 的向后兼容模式。
- 不修改副本轴（`kind: "encounter"`）的 schema v4 结构、`TimelineScheduleReader` 与 `EncounterPhaseTracker` 核心状态机语义。
- 不放宽沙箱安全边界（`async`、`unsafe`、IO、反射、`System.Delegate` 滥用与动态字符串标识仍被编译期拒绝）。
- 不把离线仿真或 L1–L5 通过结论表述为真实游戏实战验收。

## Capabilities

### New Capabilities
- 无。本变更重构既有的时间轴职业策略契约与执行模型。

### Modified Capabilities
- `combat-routine-trigger-timeline`：将职业应对轴从有界 JSON 节点树重构为阶段感知的受控 C# 脚本注册模型（`ITimelineJobScript`/`ITimelineJobPlan`/`ITimelineJobContext`），规定编译期形状规则、确定性计划提取、运行时派发/轮询/确认/阶段边界与熔断隔离语义。

## Impact

- **Contracts ABI**（`src/AEAssist4.CombatRoutine.Contracts/`）：`Timeline/Scripting/*`、`Timeline/TimelineDocumentValidator.cs`、`Rotation/AcrTimelineApiDocument.cs`。
- **脚本编译与静态分析**（`src/AEAssist4.Timeline.Scripting/`）：`TimelineScriptSecurityAnalyzer`（`sec-v5`）、`TimelineScriptShapeAnalyzer`、`TimelineCompiledJobPlan`、`TimelineScriptPlanExtractor`、`TimelineScriptCompiler`（`{hash}.meta.json` 缓存）。
- **宿主运行时与测试**（后续 Wave 2A）：`src/AEAssist4/Modules/CombatRoutine/Timeline/`、仿真器与 `test/AEAssist4.CombatRoutine.Tests/`。
- **ACR 工具与策略**（后续 Wave 2B/3）：`acr/tools/AEAssist4.Timeline.Validator/` 与 `acr/config/timelines/`、`acr/test/AEAssist4.CombatRoutine.AcrTests/`。
