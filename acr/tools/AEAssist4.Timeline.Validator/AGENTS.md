# AEAssist4.Timeline.Validator — 时间轴与 ACR 离线校验 CLI

时间轴、副本轴 JSON 与外部 ACR 包的离线校验/生成/评测 CLI（输出 `Output/Tools/Timeline.Validator/`）。

## 直属类型与子目录

- `Program`：CLI 子命令路由与退出码分发。
- `SharedAssemblyResolver`：模块初始化器兜底从 `Core/` 解析与宿主共享的 Roslyn 程序集（`Microsoft.CodeAnalysis*`），供打包后的 `TimelineSkills/cli/` 运行。
- `TimelineCliConfig`：用户级持久化配置（`%LocalAppData%\AEAssist4\timeline-cli.json`），管理 FFLogs OAuth 凭据、区服与 `Timelines/` 根目录探测。
- `TimelineDeployer` / `TimelineDeployOptions` / `TimelineDeployResult`：先校验源文档，再部署 `.encounter.json`、`.job.json` 与关联 `scripts[]` 至 `Timelines/encounters/` 与 `Timelines/jobs/`，覆盖前自动 `.bak` 备份。
- `Validation/`：
  - `VerifyAcrCommand` / `VerifyAcrEntryReport` / `VerifyAcrReport`（`verify-acr`）：加载并冻结 ACR 包、导出能力清单、运行无头战斗烟雾检查。
  - `CapabilitiesCommand` / `ExportedAcrPackage`（`export-capabilities`、`export-api`）：通过宿主 `PackageAssemblyLoadContext` 与 `JobCatalog` 导出标准化 `AcrCapabilityManifest` 与 `AcrTimelineApiDocument`（缓存同目录未变更的 ACR 导出结果）。
  - `TimelineValidatorRunner` / `ValidationRequest` / `ValidationReport` / `ValidationReportSerializer` / `ValidationFinding` / `ValidationLevelResult` / `ValidationLevel` / `ValidationSeverity` 与 `TimelineL1Validator`–`TimelineL5Simulator`（`validate`）：L1–L5 五级时间轴校验（L1 清单结构/指纹/双端 `scripts[]` 存在性、L2 阶段图/`TLSC*`/`TLPL*`/`TLEN*`/`SEC*`/`CS*`、仅封包触发无回退告警 `L2-PACKET-ONLY-TRIGGER-NO-FALLBACK` 及 `Variable` 校验 `L2-UNDECLARED-ENCOUNTER-VARIABLE`/`L2-INVALID-ENCOUNTER-VARIABLE-VALUE`、L3 命令参数/能力绑定/CD 推演/爆发停手重叠、L4 脚本安全/200 帧预算 `<0.2ms`/ALC 卸载，支持纯 `--encounter` 独立运行 `EncounterSensorHost`、L5 多路径仿真含非读条脉冲与 `Variable` 分支轨迹合成，支持 `FastSimulation` 与 `ScriptOverrides`）。
  - `SyncEncounterCommand`（`sync-encounter`）：副本轴改动后级联同步依赖 `.job.json` 的 `encounterHash` 并校验 L1–L3 无断裂。
  - `EvalBardCommand` / `BardEvalModels`（`BardScenarioMetrics`、`FflogsReferenceSummary`、`BardEvalComparisonRow`、`BardEvalAggregate`、`BardEvalBaselineDiff`、`BardScenarioDelta`、`BardEvalReport`）/ `FflogsBardReferenceLoader`（`eval-bard`）：诗人多场景多种子策略仿真评测、FFLogs Top-20 序列对照与基线防退化对比。
  - `EvalAcrCommand` / `AcrEvalModels`（`AcrScenarioMetrics`、`AcrEvalAggregate`、`AcrScenarioDelta`、`AcrEvalBaselineDiff`、`AcrEvalReport`）（`eval-acr`）：跨职业（`mch`/`pct`/`war`/`whm`/`bard`）多场景多种子纯优先级策略评测与 `--compare` 基线对比。
  - `EncounterReplay` / `ReplayOracle` / `ReplayBoundary` / `ReplayVisit` / `ReplayResult`（`replay-encounter`）：按独立回放判据（`*.replay.json`）将 FFLogs 缓存中的读条边沿、动作效果（`ActionEffect`）、状态变化（`StatusApplied`/`StatusRemoved` + `StatusSnapshot`）、HP 与可选中变化投影到阶段追踪器，支持 `Pool` 乱序池组与 `Effect` 锚点，校验入段顺序与 ≤500ms 时钟误差。
- `Generation/`：`generate-encounter`、`analyze-encounter`、`compose-encounter`、`generate-job`、`parse-job`、`audit-mechanics`、`inspect`。`FflogsEncounterSampler` 要求 `cacheSchemaVersion >= 2`（含 `Friendlies/Casts` 玩家防御技能流，支持 `--resample` 强制重采样）；`DefensiveActionCatalog` 与 `PlayerResponseEventFilter` 执行 4 信号玩家响应蒸馏与多段伤害折叠；`MultiLogPhaseAnalyzer` 负责跨日志采样与 `compose-encounter`（支持 `--phase-spec` JSON 与 `--phase-script` C# 阶段规格 DSL：`IEncounterPhaseSpecScript`/`EncounterPhaseSpecBuilder`/`TriggerSpec`/`PhaseSpecScriptCompiler`，支持 `pool` 乱序池、`keepActions`、`eventKind: cast|effect|status`、`expectedDurationMs` 与触发器种类 `0..16` 序列化）；`JobTimelineGenerator` 生成精简 `.job.json` + 多阶段组 `scripts/P*.cs`（`ITimelineJobScript`）；`JobPlanProjector`（`parse-job`）将 `TimelineCompiledJobPlan` 投影为 camelCase `JobPlanProjection` JSON；`MechanicBinding` 负责机制语义审计。
- `Studio/`：`init`、`deploy`、`studio` 本地交互式可视化服务，拆分为 `TimelineStudioServer`（HTTP 调度）、`StudioStaticAssets`（`/assets/*` 与 `ETag` 投递）、`StudioWorkspaceDiscovery`（mtime 缓存发现）、`StudioPathGuard`（路径与脚本安全）及 `StudioApiContracts`。

## 子命令与退出码

- `init`：配置 FFLogs 凭据与本地时间轴目录（`%LocalAppData%\AEAssist4\timeline-cli.json`）。
- `deploy`：部署 `.encounter.json` / `.job.json` 及引用脚本至游戏时间轴目录。
- `studio`：启动本地 Timeline Studio Gantt Web 界面。
- `export-capabilities`：导出 ACR 能力清单 JSON（`acr-capabilities.<acrId>.json`）。
- `export-api`：导出每个 ACR 的 `timeline-api.md` 与 `timeline-api.json`。
- `verify-acr`：离线自检 ACR 包（加载冻结 + 能力导出 + 战斗烟雾）。
- `eval-bard`：运行诗人多场景多种子仿真评测，可选 FFLogs 对照与 `--compare --fail-below-baseline` 防退化门禁。
- `eval-acr`：运行指定职业（`--job <mch|pct|war|whm|bard>`）多场景多种子策略评测与 `--compare --fail-below-baseline` 门禁。
- `validate` / `sync-encounter` / `replay-encounter` / `generate-encounter` / `analyze-encounter` / `compose-encounter` / `generate-job` / `parse-job` / `audit-mechanics` / `inspect` / `--file` / `--dir`：
  - `sync-encounter`：级联同步引用该副本轴的 `.job.json` `encounterHash` 并执行 L1–L3 绑定防断裂校验。
  - `generate-encounter` / `analyze-encounter`：支持 `--resample` 忽略旧版缓存（`cacheSchemaVersion < 2`）并强制在线重采样；v2 样本默认启用 4 信号玩家响应蒸馏。
  - `replay-encounter`：用独立回放判据验证副本轴阶段转换与时钟误差。
  - `analyze-encounter`：采样并归一化多场 FFLogs 日志，输出阶段候选与事件序列分析 JSON。
  - `compose-encounter`：将分析 JSON 与阶段规格（`--phase-spec *.phases.json` 或 `--phase-script *.phases.cs`）机械合成为 `.encounter.json` 并跑 L1+L2。
  - `generate-job`：生成精简 `.job.json`（含 `territoryId`/`encounterHash`/`scripts[]`）与多阶段组 `scripts/P*.cs` 脚手架。
  - `parse-job`：编译并提取职业脚本计划，输出 `{ ok, projection, diagnostics }` camelCase JSON。
  - `audit-mechanics`：审计副本轴可引用的机制事件与缺口。
  - `inspect`：编译并审阅 `.job.json` + `scripts[]`，输出阶段覆盖、CD 余量、条件分支 `⚡` 与未覆盖高危事件报告。
- 退出码：`0` 全部通过；`1` 存在校验/自检/评测退化失败、未匹配到有效 ACR 或文件不可读；`2` 参数错误、目录不存在或未匹配到任何 JSON 文件。

## 验证

```powershell
dotnet exec Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll verify-acr --acr-dir Output/Release/ACR
dotnet exec Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll export-api --acr-dir Output/Release/ACR --acr BardAI --out-dir artifacts/timeline-api
dotnet exec Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll validate --level=all --encounter <fight.encounter.json> --job <fight.job.json>
dotnet exec Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-acr --job pct --acr-dir Output/Release/ACR --seeds 1,2,3
```
