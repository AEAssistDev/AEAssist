# AEAssist4.CombatRoutine.AcrTests — ACR 侧场景与门禁

诗人/机工的端到端场景、Planner 内核语义、包生命周期、UI 接线与 ACR 文档网。宿主对象全部经 `HostTestKit` DLL 访问，不读宿主源码。

ProjectReference：`BardAI`、`MachinistAI`（`ReferenceOutputAssembly=false`，只做构建依赖）、`BardAI.Trainer`、`CombatRoutine.Training`、`JobPack.Bard`、`JobPack.Machinist`；宿主 DLL 引用 `Core`、`Simulation`、`Simulator`、`Contracts`、`JobPack.Contracts`、`ImGuiEx`、`HostTestKit`。

## 目录

- `Assets/` — `benchmark-profile.json`、`broken.loc.zh-cn.json`（故意写坏的翻译，内嵌给生产验收当坏包）
- `Bard/` — 诗人规则/爆发/起手/复唱反查、模拟器场景、AI 包阈值、训练器 objective、FFLogs 重放、boss 轴契约、观测投影、候选生成与收益算术
- `Planning/` — 内核语义门禁：`PlannerState`、DoT 快照、约束集、Bard 内核与奖励；只测"内核怎么算"，不测"引擎怎么搜"
- `Dataset/` — 训练器 `Dataset/` 与 `Fflogs/` 的跨层门禁
- `Analysis/` — 训练器 `Analysis/` 与 `Search/`、`Genome/` 的跨层门禁：优先级模型/后悔账（`PriorityRegret*`）、发现器（`Gene*`）、结构基因搜索与 CMA-ES（`GenomeSearchTests` 等）
- `DeathRecovery/` — 死亡恢复读数的自由函数门禁（`DeathRecoveryDotDowntimeTests` 钉 `dotDowntimeMs` 的四个事实真值表）
- `Lifecycle/` — 包会话、ALC 回收、生产验收
- `Fixtures/` — 共用夹具（`SyntheticBardParse` 等依赖 BardAI/Trainer 的替身）
- `World/` — 从宿主搬来的世界内容测试（`SimulatedCombatWorldTests`、`SimulatedBardEffectDataTests`、`SimulatedGaugeEffectTests`、`SimulatedGaugeRuleTests`、`EventLedgerCounterexampleTests`；命名空间仍是 `AEAssist4.CombatRoutine.Tests`）
- 根 — `BardSmokeCheckTests`、`MachinistCombatRunTests`、`PlanConstraintSourceTests`、`SimulatedActionKeyTableTests`、`SimulatedSkillTableTests`、`RepositoryRoots`

## 不变量

1. 仓库根以 `AEAssist.ACR.sln` 为标记（`RepositoryRoots.Find()`）；`Output/<配置>/ACR/` 可能在上一级（本仓开发时留在宿主仓根），用 `RepositoryRoots.OutputRoot()` 找（配置取自测试程序集路径）。
2. 宿主的 `InternalsVisibleTo` 不覆盖本工程；需要宿主 internal 类型时先把它公开进 `HostTestKit` 或宿主 SDK，不要在本工程靠 IVT 绕。
3. ACR 包与 Trainer 的 `InternalsVisibleTo` 指向 `AEAssist4.CombatRoutine.AcrTests`（连同 `Fidelity`）。
4. `[Collection(CoreLoggerSinkCollection.Name)]`（`Lifecycle/CoreLoggerSinkCollection.cs`，`DisableParallelization = true`）是本工程**唯一**允许动全进程状态的地方，与其余集合并行即出错：换 `CoreLogger` 双写目标的 `SimulatorBardScenarioTests`、`OverlaySimulatorWiringTests`、`OverlayHotkeyInvocationTests`、`WorldProbeBardLinesTests`、`MachinistCombatRunTests`，装职业包的 `ProductionAcceptanceTests`、`PackageSessionTests`。两族合成一个集合是因为撞的是同一批进程静态（sink、`JobPackRegistry`、`HostSharedAssemblies`）；分成两个独占集合时它们的先后由调度器决定，仍会互相穿插。曾经的症状：机器重载时 `WorldProbeBardLinesTests` 的 `Assert.Single()` 拿到空集合（日志被并行的类换了 sink），以及 `ProcScriptDerivationTests` 从 5349 漂到 5343（注册表在重放中途被换）。
5. 新加"换 sink"或"装载职业包"的测试，直接进上面这个集合，不要另建集合。
6. 模拟器窗口类测试要用 OpenTK 4.9.3（本工程显式 `PackageReference`，不靠传递）。

## 验证

```powershell
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
```
