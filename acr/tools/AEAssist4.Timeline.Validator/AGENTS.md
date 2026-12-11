# AEAssist4.Timeline.Validator — 时间轴与 ACR 离线校验 CLI

时间轴、副本轴 JSON 与外部 ACR 包的离线校验/生成/评测 CLI（输出 `Output/Tools/Timeline.Validator/`）。

## 直属类型与子目录

- `Program`：CLI 子命令路由与退出码分发。
- `TimelineCliConfig`：用户级持久化配置（`%LocalAppData%\AEAssist4\timeline-cli.json`），管理 FFLogs OAuth 凭据、区服与 `Timelines/` 根目录探测。
- `TimelineDeployer` / `TimelineDeployOptions` / `TimelineDeployResult`：先校验源文档，再部署 `.encounter.json`、`.job.json` 与关联 `scripts[]` 至 `Timelines/encounters/` 与 `Timelines/jobs/`，覆盖前自动 `.bak` 备份。
- `Validation/`：
  - `VerifyAcrCommand` / `VerifyAcrEntryReport` / `VerifyAcrReport`（`verify-acr`）：加载并冻结 ACR 包与可选职业包、导出能力清单、运行无头战斗烟雾检查。
  - `CapabilitiesCommand` / `ExportedAcrPackage`（`export-capabilities`、`export-api`）：通过宿主 `PackageAssemblyLoadContext` 与 `JobPackCatalog` 导出标准化 `AcrCapabilityManifest` 与 `AcrTimelineApiDocument`（缓存同目录未变更的 ACR 导出结果）。
  - `TimelineValidatorRunner` / `ValidationRequest` / `ValidationReport` / `ValidationReportSerializer` / `ValidationFinding` / `ValidationLevelResult` / `ValidationLevel` / `ValidationSeverity` 与 `TimelineL1Validator`–`TimelineL5Simulator`（`validate`）：L1–L5 五级时间轴校验（L1 结构/指纹、L2 阶段图/下沉、L3 能力绑定/CD 推导、L4 脚本沙箱/帧预算、L5 多路径仿真，支持 `FastSimulation` 快速单轨预览）。
  - `EvalBardCommand` / `BardEvalModels`（`BardScenarioMetrics`、`FflogsReferenceSummary`、`BardEvalComparisonRow`、`BardEvalAggregate`、`BardEvalBaselineDiff`、`BardScenarioDelta`、`BardEvalReport`）/ `FflogsBardReferenceLoader`（`eval-bard`）：诗人多场景多种子策略仿真评测、FFLogs Top-20 序列对照与基线防退化对比。
  - `EvalAcrCommand` / `AcrEvalModels`（`AcrScenarioMetrics`、`AcrEvalAggregate`、`AcrScenarioDelta`、`AcrEvalBaselineDiff`、`AcrEvalReport`）（`eval-acr`）：跨职业（`mch`/`pct`/`war`/`whm`/`bard`）多场景多种子纯优先级策略评测与 `--compare` 基线对比。
- `Generation/`：`generate-encounter`、`generate-job`、`inspect`。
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
- `validate` / `generate-encounter` / `generate-job` / `inspect` / `--file` / `--dir`。
- 退出码：`0` 全部通过；`1` 存在校验/自检/评测退化失败、未匹配到有效 ACR 或文件不可读；`2` 参数错误、目录不存在或未匹配到任何 JSON 文件。

## 验证

```powershell
dotnet exec Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll verify-acr --acr-dir Output/Release/ACR
dotnet exec Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll export-api --acr-dir Output/Release/ACR --acr BardAI --out-dir artifacts/timeline-api
dotnet exec Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll validate --level=all --encounter <fight.encounter.json> --job <fight.job.json>
dotnet exec Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll eval-acr --job pct --acr-dir Output/Release/ACR --seeds 1,2,3
```
