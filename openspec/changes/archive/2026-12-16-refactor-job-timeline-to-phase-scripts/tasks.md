## Wave 1: OpenSpec、Contracts ABI 与确定性脚本静态分析/计划提取

- [x] 1.1 编写 OpenSpec 变更提案（`proposal.md`、`design.md`、`tasks.md`、delta `specs/combat-routine-trigger-timeline/spec.md`），并执行 `openspec validate refactor-job-timeline-to-phase-scripts --type change` 返回退出码 0。
  - 文件范围：`openspec/changes/refactor-job-timeline-to-phase-scripts/*`
  - 验收命令：`openspec validate refactor-job-timeline-to-phase-scripts --type change`（PASS：exit 0）

- [x] 1.2 在 Contracts 中以 `ITimelineJobScript`、`ITimelineJobPlan`、`ITimelineJobContext`、`ITimelineWatchBuilder`、`ITimelineCommandConfirmBuilder`、`TimelineFrameQuery`、`TimelineAnchor`、`TimelineStatusScope` 替换旧 `ITimelineScript`/`ITimelineScriptContext`，更新 `TimelineDocumentValidator` 与 `AcrTimelineApiDocument`。
  - 文件范围：`src/AEAssist4.CombatRoutine.Contracts/Timeline/Scripting/*`、`src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineDocumentValidator.cs`、`src/AEAssist4.CombatRoutine.Contracts/Rotation/AcrTimelineApiDocument.cs`、`src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`
  - 验收命令：`dotnet build src/AEAssist4.CombatRoutine.Contracts -c Debug -p:Platform=x64`（PASS：0 warnings, 0 errors）

- [x] 1.3 在 `AEAssist4.Timeline.Scripting` 中将安全规则升级至 `sec-v5`，实现 `TimelineScriptShapeAnalyzer`（`TLSC001`–`TLSC004` + 源码范围与传递副作用提取）、`{hash}.meta.json` 缓存持久化，以及 `TimelineCompiledJobPlan` + `TimelineScriptPlanExtractor`。
  - 文件范围：`src/AEAssist4.Timeline.Scripting/*`
  - 验收命令：`dotnet build src/AEAssist4.Timeline.Scripting -c Debug -p:Platform=x64`（PASS：0 warnings, 0 errors）

**Coordinator Checkpoint 1**：Wave 1 完成后由协调者核对 `artifacts/handoff/job-script-wave1.md`，确认 Contracts 与 Scripting 构建 0 警告 0 错误，并放行 Wave 2A。

## Wave 2A: 宿主运行时执行器、加载器与宿主回归测试（后续波次）

- [x] 2A.1 将 `src/AEAssist4/Modules/CombatRoutine/Timeline/` 重构为基于 `TimelineCompiledJobPlan` 的阶段感知脚本运行时（保留熔断隔离、命令确认、阶段边界计数与 burst hold 生命周期），并移除旧行为树解释器。
  - 文件范围：`src/AEAssist4/Modules/CombatRoutine/Timeline/*`
  - 验收命令：`dotnet build src/AEAssist4 -c Debug -p:Platform=x64`（PASS：0 warnings, 0 errors）

- [x] 2A.2 更新 `test/AEAssist4.CombatRoutine.Tests/` 中契约、文档校验、脚本沙箱/形状分析/计划提取与运行时集成测试。
  - 文件范围：`test/AEAssist4.CombatRoutine.Tests/*`
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Fast`（PASS：全部宿主快速测试通过）

**Coordinator Checkpoint 2**：宿主编译与 `-Scope host -Fast` 全绿后放行 Wave 2B。

## Wave 2B: 离线校验器 L1–L5、生成器与 ACR 测试（后续波次）

- [x] 2B.1 将 `acr/tools/AEAssist4.Timeline.Validator/` 的 L1–L5 校验、Gantt 源码映射与职业策略生成切换至 `ITimelineJobScript` / `TimelineCompiledJobPlan`。
  - 文件范围：`acr/tools/AEAssist4.Timeline.Validator/*`
  - 验收命令：`dotnet build acr/tools/AEAssist4.Timeline.Validator -c Debug -p:Platform=x64`（PASS：0 warnings, 0 errors）

- [x] 2B.2 更新 `acr/test/AEAssist4.CombatRoutine.AcrTests/` 中的时间轴与策略测试。
  - 文件范围：`acr/test/AEAssist4.CombatRoutine.AcrTests/*`
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope acr -Fast`（PASS：全部 ACR 快速测试通过）

## Wave 3: 策略迁移与全仓发布门禁（后续波次）

- [x] 3.1 迁移现行职业策略与技能包模板，并运行全仓门禁验证。
  - 文件范围：`acr/config/timelines/*`、相关文档与 skill
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Full`（PASS：门禁全绿）
