## 架构总览

本变更将职业应对轴执行模型从“JSON 行为树 + 自由 `ITimelineScript`”重构为“薄 `.job.json` 清单 + 阶段感知 `ITimelineJobScript` 注册器 + 确定性静态分析与计划提取 + 运行时阶段事件执行器”。

### 1. Contracts ABI 层

- **脚本契约**（`src/AEAssist4.CombatRoutine.Contracts/Timeline/Scripting/`）：
  - `ITimelineJobScript` 仅暴露 `void Configure(ITimelineJobPlan plan)`，取代旧 `ITimelineScript`（`src/AEAssist4.CombatRoutine.Contracts/Timeline/Scripting/ITimelineScript.cs:7-26`）。
  - `ITimelineJobPlan` 提供声明与监听注册：
    - 阶段声明：`Phases(params string[] phaseIds)`
    - 运行期局部状态：`DeclareFlag(string name, bool defaultValue = false)`、`DeclareInt(string name, long defaultValue = 0)`
    - 阶段本地爆发窗：`AllowBurstWindow(string phaseId, long startMs, long endMs)`、`HoldBurstWindow(string phaseId, long startMs, long endMs)`
    - 机制与阶段监听（返回 `ITimelineWatchBuilder`）：`OnMechanic`（3 个重载：按 `eventId`、按 `(phaseId, eventId)`、按 `(phaseId, actionId, occurrence)`）、`OnPhaseEnter`、`AtPhaseTime`、`OnStatusApplied`、`OnBossCast`、`OnCombatEvent`、`OnPhaseFrame`。
  - `ITimelineWatchBuilder` 支持 `.Note(string)` 以及 7 种终端动作：`UseCommand`（3 个重载，返回 `ITimelineCommandConfirmBuilder` 供可选 `.Confirm(actionKey, timeoutMs, phaseBound)` 链式收尾）、`ApplyMutation`、`UseHotkey`、`HoldBurst`、`ReleaseBurst`、`Run(TimelineActionCallback)`、`Poll(TimelinePollingCallback)`。
  - `ITimelineJobContext` 提供 `PhaseState`、`Schedule`、`CombatElapsedMs`、`GetFlag`/`SetFlag`、`GetInt`/`SetInt`、`TryGetFact`、`InvokeCommand`（3 重载）、`ApplyMutation`、`InvokeHotkey`、`HoldBurst`/`ReleaseBurst`、`LogInfo`/`LogWarning`。
  - `TimelineFrameQuery` 提供零分配 `in CombatFrame` 查询扩展：`HasPlayerStatus`、`HasPartyStatus`、`HasBossStatus`、`HasTargetableEnemy`、`CountInjuredParty`（依赖 `CombatFrame` 的 `Player`/`Party`/`Entities`/`Statuses`/`StatusIndex`，见 `src/AEAssist4.CombatRoutine.Contracts/CombatFrame/CombatFrame.cs:7-40`）。
- **文档校验**（`src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineDocumentValidator.cs:31-255`）：
  - `HostTopLevelProperties` 收敛为 `schemaVersion`、`kind`、`id`、`title`、`territoryId`、`acrId`、`encounterId`、`encounterHash`、`scripts`、`evidence`、`unresolved`。
  - `encounter` 文档校验路径（`EncounterDocumentTopLevelProperties` + `TimelineScheduleReader.Read`）保持不变；`job` 文档要求非空 `acrId`、`encounterId`、16 位小写十六进制 `encounterHash`、非空 `scripts[]`（`TryValidateRelativeScriptPath`）与可选正整数 `territoryId`，删除旧节点树、`variables`、`rules`、`mitigationPlan`、`burstPlan` 与职业内联 `schedule` 校验。
- **ACR API 文档**（`src/AEAssist4.CombatRoutine.Contracts/Rotation/AcrTimelineApiDocument.cs:233-263`）：
  - `AppendScriptTemplate` 输出 `## Minimal ITimelineJobScript Template`，展示 `Configure(ITimelineJobPlan plan)`、`plan.Phases("p1")`、`plan.OnMechanic(...)` 与 `.Run(OnCustomCheck)`。

### 2. 编译沙箱、形状分析与计划提取（`src/AEAssist4.Timeline.Scripting/`）

- **安全分析**（`TimelineScriptSecurityAnalyzer.cs:18`）：规则版本升级为 `"sec-v5"`，目标接口改为 `ITimelineJobScript`。方法组转换到 `TimelineActionCallback`/`TimelinePollingCallback` 在 Roslyn 语义上引用用户方法符号，不触及 `System.Delegate`/`System.MulticastDelegate` 成员或 `Delegate.CreateDelegate`，因此与 `SEC006` 兼容；`TimelineScriptExecutionGuardRewriter`（`TimelineScriptExecutionGuardRewriter.cs:228-254`）继续为所有脚本方法及私有辅助函数注入调用深度与燃料预算守卫。
- **形状分析**（`TimelineScriptShapeAnalyzer.cs`）：实现 `TLSC001`–`TLSC004`：
  - `TLSC001`：`Configure` 体仅允许 `const` 局部变量声明与以 `plan` 参数为根的流式调用表达式语句；禁止分支、循环、`try`、`goto`、`?:`、Lambda 与非 `plan` 调用（允许 `TimelineValue.From*` 参数构造）。
  - `TLSC002`：所有 `plan.On*` / `plan.AtPhaseTime` 链必须以 `UseCommand`、`ApplyMutation`、`UseHotkey`、`HoldBurst`、`ReleaseBurst`、`Run`、`Poll` 或 `Confirm` 之一结尾。
  - `TLSC003`：`.Run(...)` 与 `.Poll(...)` 的参数必须是解析到本编译程序集内方法的方法组，拒绝 Lambda、匿名方法与显式委托构造。
  - `TLSC004`：所有注册标识符与回调内 `ITimelineJobContext` 标识符参数（命令名、参数名、变更键、热键键、确认键、事实名、标志名、整数名）必须是编译期非空常量字符串。
  - **静态元数据与缓存**：按类顺序提取 `RegistrationSpans`，按处理方法提取 `HandlerMethodSpan` 与传递遍历私有辅助方法收集的 `ExtractedHandlerEffects`（`Commands`/`Mutations`/`Hotkeys`/`FactsRead`/`FlagsRead`/`FlagsWritten`/`IntsRead`/`IntsWritten`/`CallsHoldBurst`/`CallsReleaseBurst`）。`TimelineScriptCompiler` 将 `TimelineScriptStaticMetadata` 原子落盘为 `{hash}.meta.json` 与 `{hash}.meta.json.sha256`；缓存命中时校验并反序列化（缺失或校验失败时回退对源码重新静态分析，确保冷热路径输出一致）。
- **计划提取**（`TimelineCompiledJobPlan.cs` 与 `TimelineScriptPlanExtractor.cs`）：
  - 对已加载的每个 `ITimelineJobScript` 实例执行 `Configure(recordingBuilder)`（不触发任何运行时回调），按序号配对 `RegistrationSpans` 并按 `Delegate.Method` 关联 `HandlerMethodSpan` 与 `ExtractedHandlerEffects`。
  - 校验 `Phases(...)` 非空且合法（无 `PhaseGraph` 时仅允许 `"*"` 或 `"global"`，有 `PhaseGraph` 时须为图内阶段或 `"*"`），校验所有监听的 `phaseId` 归属已声明阶段。
  - 依据 `encounterSchedule` 解析 `OnMechanic`（支持 `eventId`、`(phaseId, eventId)` 与 `(phaseId, actionId, occurrence)`），计算 `ResolvedEventId`、`ResolvedPhaseId`、`EventOffsetMs`、`EventImpactMs`、`TriggerOffsetMs`、`LeadMs`、`WindowMs`。
  - 将阶段本地 `BurstWindows` 沿 `TimelinePhaseGraph` 的 BFS 期望时长（或无图时的全局 `0`）投影为 `TimelineBurstWindow[]` 供 `TimelineSchedule.WithBurstWindows` 使用。
  - 校验声明的标志与整数唯一性，并核对处理函数读写集合均已事先声明，以及 `phaseBound: true` 与 `PhaseGraph` 的匹配性。

### 3. 运行时与工具链迁出规划（后续波次）

- **Wave 2A（宿主运行时与测试）**：在 `src/AEAssist4/Modules/CombatRoutine/Timeline/` 替换执行引擎，以 `TimelineScriptHost` 驱动 `TimelineCompiledJobPlan`，保留熔断隔离（初始化 1 次、连续 3 次或连续 5 帧 > 1.0ms 跳闸）、命令确认与阶段边界计数，移除旧行为树解释器并更新宿主测试。
- **Wave 2B（离线校验与生成器）**：将 `acr/tools/AEAssist4.Timeline.Validator/` 的 L1–L5 校验、Gantt 报告与策略生成器切换为基于 `ITimelineJobScript` 与 `TimelineCompiledJobPlan` 的管线，移除旧 JSON 策略合成。
- **Wave 3（真实策略迁移与全仓门禁）**：将试点策略迁移至新 `.job.json` + `.cs` 格式并通过全量门禁验证。
