# AEAssist4.CombatRoutine.AcrTests — ACR 侧场景与门禁测试

覆盖诗人、机工士、白魔法师、战士端到端场景、Planning 内核语义、公共库、包生命周期、宿主接线与 UI 行为。对宿主内部面一律经 `AEAssist4.HostTestKit` 访问。

工程依赖：宿主侧引用 `AEAssist4`、`Simulation`、`Simulator.Mocks`、`Contracts`、`ImGuiEx`、`HostTestKit`；ACR 侧引用 `AEAssist4.ACR.Common`、`BardAI`、四个 `JobPack.*`、`BardAI.Trainer`、`BardAI.Research`、`CombatRoutine.Training`，以及 `MachinistAI` / `WhiteMageAI` / `WarriorAI` / `PictomancerAI`（`ReferenceOutputAssembly=false`，仅作构建依赖以确保产物落盘）。

## 直属类型

`AcrCommonTests`、`BardSmokeCheckTests`、`JobPackRegistration`（`ModuleInitializer` 注册四职业包）、`MachinistCombatRunTests`、`PackageOutputHygieneTests`、`PlanConstraintSourceTests`、`RepositoryRoots`、`SimulatedActionKeyTableTests`、`SimulatedActionTableTests`、`WarriorCombatRunTests`、`WhiteMageCombatRunTests`。

## 目录

| 目录 | 职责 |
|---|---|
| `Analysis/` | 训练器 `Analysis/`、`Search/`、`Genome/` 跨层测试（优先模型/后悔账、基因发现、结构基因与 CMA-ES 搜索） |
| `Assets/` | 测试静态资产：`benchmark-profile.json` 与内嵌坏翻译 `broken.loc.zh-cn.json` |
| `Bard/` | 诗人规则、爆发/起手/复唱反查、模拟器场景、AI 阈值、目标函数、FFLogs 重放、投影与候选收益测试 |
| `Dataset/` | 训练器 `Dataset/` 与 `Fflogs/` 跨层测试 |
| `DeathRecovery/` | 死亡恢复读数自由函数测试（`DeathRecoveryDotDowntimeTests` 四态真值表等） |
| `Fixtures/` | 依赖 BardAI / Trainer 的共用测试夹具 |
| `Hosting/` | 宿主服务目标准入与真实目录射程门禁测试（`CombatRoutineServiceTargetTests`、`RealCatalogRangeGateTests`） |
| `Lifecycle/` | 包会话、ALC 可回收性、生产验收与独占串行集合 `CoreLoggerSinkCollection` |
| `Planning/` | 规划内核语义测试（`PlannerState`、DoT 快照、约束集、Bard 内核与奖励） |
| `Ui/` | 覆层与模拟器接线测试（`OverlaySimulatorWiringTests`） |
| `World/` | 模拟世界内容、量谱规则与事件账本反例测试 |

## 本地约定与失败模式

1. **仓库与产物路径**：ACR 根以 `AEAssist.ACR.sln` 为标记（`RepositoryRoots.Find()`）；包输出通过 `RepositoryRoots.OutputRoot()` 定位 `Output/<配置>/ACR/`；夹具从构建期复制的 `host-fixtures/` 读取。
2. **IVT 边界**：ACR 包与 Trainer 的 `InternalsVisibleTo` 面向本工程；宿主 `InternalsVisibleTo` 不包含本工程，宿主能力统一经 `HostTestKit` 暴露。
3. **进程级静态串行化**：`[Collection(CoreLoggerSinkCollection.Name)]`（集合定义类 `CoreLoggerSinkCollection`，`DisableParallelization = true`，集合名 `CoreLoggerSinkCollection.Name = "CoreLogger Dalamud sink"`）是本工程唯一允许修改进程静态（`CoreLogger` 双写 sink、`JobPackRegistry`、`HostSharedAssemblies`）的集合。当前成员包含 `PackageSessionTests`、`ProductionAcceptanceTests`、`MachinistCombatRunTests`、`WarriorCombatRunTests`、`WhiteMageCombatRunTests`、`SimulatorBardScenarioTests`、`WorldProbeBardLinesTests`、`OverlaySimulatorWiringTests`。任何改动 sink 或装载职业包的新测试必须加入该集合，不可另建独占集合（不同独占集合之间仍会被 xUnit 交错调度，导致探针断言空集或重放注册表漂移）。

## 验证

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
```
