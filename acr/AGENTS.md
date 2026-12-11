# ACR 半边

ACR 包半边仓库根，包含独立解决方案 `AEAssist.ACR.sln`、`Directory.Build.props`、文档（`docs/`）、数据（`config/`）与能力规格（`openspec/`）。配置为 `Debug` / `Release`，平台 `x64`。

**跨半依赖**：`acr/` 下全部 `.csproj` 无条件通过 `<ProjectReference>` 引用宿主工程（生产 ACR 与职业包对宿主程序集设 `Private=false`）。`AcrTests.csproj` 支持通过 `HostFixturesDir` 覆盖宿主战斗夹具目录；5 个生产 ACR 工程均启用 `GenerateTimelineApiDocs=true`，编译期自动在包输出目录生成 `timeline-api.md` 与 `timeline-api.json`。

## 目录表

| 目录 | 职责 |
|---|---|
| `src/AEAssist.ACR.BardAI` | 100 级 PvE 诗人包（`BardAI.dll`）：基于 `PriorityChain` 与 `BardContext` 的零分配纯优先级循环，含三大浮窗、`BardDebugPanel`、参数化时间轴命令与 5 项 `bard.*` 实时事实 |
| `src/AEAssist.ACR.MachinistAI` | 1–100 级 PvE 机工士包（`MachinistAI.dll`）：单体与 AoE 循环、倒计时起手、减伤与目标评分 |
| `src/AEAssist.ACR.PictomancerAI` | 绘灵法师包（`PictomancerAI.dll`）：画作调度、循环与减伤 |
| `src/AEAssist.ACR.WhiteMageAI` | 1–100 级 PvE 白魔法师包（`WhiteMageAI.dll`）：治疗、驱散、团减与输出 |
| `src/AEAssist.ACR.WarriorAI` | 1–100 级 PvE 战士包（`WarriorAI.dll`）：单体、AoE、兽魂、仇恨、爆发与自保 |
| `src/AEAssist4.ACR.Common` | 五个生产包共享的纯值查询（`AcrTimelineView` / `RaidBuffQuery` / `TargetQuery` / `ActionReadyQuery` / `PartyQuery`）、通用守卫、`Priority/`（`PriorityRule` / `PriorityChain` / `DecisionTraceRing`）与 `Ui/`（`AcrStandardUiBuilder` / `PriorityDebugPanelBase` / `PriorityDebugSnapshot`），随包发布 |
| `src/AEAssist4.JobPack.Bard` | 诗人职业包（`BardAI.jobpack.dll`）：动作表、量谱模型、规则与 `BardJobFacts`、动画锁档位与 `WORLD` 探针 |
| `src/AEAssist4.JobPack.Machinist` | 机工士职业包（`MachinistAI.jobpack.dll`）：动作表、量谱模型、手写事实与 AoE 复盘探针 |
| `src/AEAssist4.JobPack.Pictomancer` | 绘灵法师职业包（`PictomancerAI.jobpack.dll`）：动作表、量谱模型、`PictomancerSimulationHooks`、`PictomancerProbeTracker` 与 4 项量谱字段（`palette` / `paint` / `canvasFlags` / `creatureFlags`） |
| `src/AEAssist4.JobPack.WhiteMage` | 白魔法师职业包（`WhiteMageAI.jobpack.dll`）：动作表、量谱模型、事实与真机读数 |
| `src/AEAssist4.JobPack.Warrior` | 战士职业包（`WarriorAI.jobpack.dll`）：动作表、兽魂量谱、真机读数与 `WarriorJobClient.TankStance` |
| `test/AEAssist4.CombatRoutine.AcrTests` | 五职业端到端场景、纯优先级规则、时间轴联动、生命周期与 UI 接线测试 |
| `test/AEAssist4.CombatRoutine.Benchmarks` | 每帧分配基准（19 档，覆盖四职业决策热路径——不含绘灵法师——与公共调度原语） |
| `tools/AEAssist4.Timeline.Validator` | 时间轴 JSON 生成、五级离线校验（L1–L5）、Studio 编辑器、`export-api`、`verify-acr`、`eval-bard` 与 `eval-acr` |
| `docs/` | ACR 现行参考文档，入口 `docs/README.md` |
| `config/` | 职业能力档案（`job-profiles/*.json`），见 `config/README.md` |
| `openspec/` | ACR 能力规格 |

## 引用与输出约定

- 五个入口包（`BardAI` / `MachinistAI` / `PictomancerAI` / `WhiteMageAI` / `WarriorAI`）对宿主 DLL 一律 `Private=false`；共享库 `AEAssist4.ACR.Common` 随入口包发布。
- 五个职业内容包（`AEAssist4.JobPack.*`）只 `Private=false` 引用宿主的 `Contracts` 与 `JobPack.Contracts`；入口包以 `Private=false` 引用对应职业包；宿主经可回收 `JobPackAssemblyLoadContext` 按目录装载/卸载 `<文件夹名>.jobpack.dll`。
- 可执行工程（`Benchmarks`、`AcrTests`、`Timeline.Validator`）复制宿主运行时 DLL 至输出目录（`Private=true`）。
- 生产包输出落点：`Output/<配置>/ACR/<文件夹名>/<文件夹名>.dll`，同目录并列 `<文件夹名>.jobpack.dll`；工具输出在 `Output/Tools/`。

## 验证

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet acr/test/AEAssist4.CombatRoutine.AcrTests/bin/x64/Debug/AEAssist4.CombatRoutine.AcrTests.dll -automated -noColor
```

完整发布门禁清单见 `docs/combat-routine-release-baseline.md`。
