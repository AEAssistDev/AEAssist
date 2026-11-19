# AEAssist4.CombatRoutine.Tests — 宿主的跨层门禁

契约程序集有没有漏出委托、宿主每帧管线与线程、生命周期、UI 与文档网。诗人/机工场景与 Planner 内核门禁已迁到 `acr/test/AEAssist4.CombatRoutine.AcrTests`；两边共用 `test/AEAssist4.HostTestKit` 的公开夹具。

ProjectReference：Contracts、Core、ImGuiEx、HostTestKit、Simulator、Simulation。宿主源码一律走 `HostTestKit` 公开面，本工程不再靠 Core 的 `InternalsVisibleTo`；职业包 ABI 经 Simulation 与 Core 的引用间接可见，本工程不直接引 `acr/`。

## 目录（直属子目录）

- `Assets/` — 夹具 JSON：`windurst-alexander-adds.json`（实际战斗的敌人状态、死亡变化与来源摘要）
- `Authoring/` — 设置读取、帧查询、意图、resolver 命名、AOE 几何、本地化覆盖、热键输入
- `Contracts/` — 契约反射快照、ABI 边界、发布器故障、21 职业量谱映射
- `DocsNets/` — 五条文档/规格网
- `Hosting/` — 线程、每帧管线、宿主服务面、时间轴解释器
- `Scheduling/` — 决策管线、窗口、时间来源、暂停线性化、优先请求
- `Ui/` — `RotationUi*` / `Hotkey*` / `Overlay*` / `CustomUiTab*` / `ImGuiEx*`

## 直属类型

- 世界与模拟器：`SimulatedCombatWorldEventTests`、`SimulatedCombatWorldCoreTests`、`SimulatedCombatWorldTimelineTests`、`SimulatedActionLedgerTests`、`SimulatedCountdownTests`、`SimulatedPartyModelTests`、`SimulatorArgumentTests`、`SimulatorLevelArgumentTests`
- 真机实体分类：`MemApiEntityClassificationTests` 走帧适配器，验证友方战斗 NPC 不计入范围覆盖，训练木桩仍可攻击。
- Debug RPC：`DebugRpcAuthTests`、`DebugRpcCombatSectionsTests`、`DebugRpcEndToEndTests`、`DebugRpcHttpTests`、`DebugRpcProjectionTests`、`DebugRpcRuntimeSectionTests`、`DebugRpcSchedulerSurfaceTests`、`DebugRpcSettingsTests`、`DebugRpcStatsSectionTests`、`DebugRpcThreadAffinityTests`、`DebugVerdictRegisterTests`
- 时钟、约束与反例：`ClockPrecisionTests`、`EventLedgerCounterexampleTests`、`TargetLifecycleCounterexampleTests`、`JobFactsBoundaryTests`
- 设置与界面：`OrderedListEditTests`、`OverlayGridTests`、`OverlayLayoutEditTests`、`OverlayLayoutReconcileTests`、`OverlayLayoutSessionTests`、`SettingPresetTests`、`DefaultsResetTests`、`UiSectionsTests`、`StepFormattingTests`、`SchedulingPolicyHintTests`、`PlanProgressSequenceTests`、`LogKeyPeriodicGateTests`、`HostAbilitiesClockTests`、`RecycledTargetIdentityTests`

## 横向不变量

1. `xUnit1051` / `xUnit1031` / `xUnit2013` / `xUnit2029` 在本工程是编译错误。
2. 无头进程没有 ImGui context：真 ImGui 调用是进程级访问违例；判据只落在纯函数、纯数据、订阅表与 IL 上。
3. `[Collection("CoreLogger Dalamud sink")]` 里的类不能并行：`RotationUiTests`、`OverlayHotkeyInvocationTests`、`DebugRpcEndToEndTests`、`DebugRpcSettingsTests`、`WorldProbeBardLinesTests`——都碰进程级日志双写目标，撞上就是假红。碰 `SetDalamudLog` 的测试必须进这个 collection。
3b. `[Collection(JobPackRegistryCollection.Name)]`（`Contracts/JobPackRegistryCollection.cs`，`DisableParallelization = true`）里的类与世界其它测试**串行**：`JobPackCatalogTests`、`JobPackRegistryTests`、`JobGaugeMappingTests`。它们读写进程级 `JobPackRegistry`；`JobPackCatalogTests` 会把 HostTestKit 里所有 `IJobPack`（含占 Bard 的 `GaugeBoundsJobPack`）注册进去，与 `JobGaugeMappingTests` 的 21 职业遍历并行时"Bard 归谁"取决于赛跑。碰注册表的测试请进这个集合。
4. `--no-build` 有两个输出目录（`bin/x64/Release/`、`bin/Release/`）：加 `-p:Platform=x64`，否则读到上一份 DLL。
5. "作者能读到的事实"两侧都落测试：Contracts 侧钉读不到（`null`/`false`），Core 侧钉真实判决。
6. Snapshot 测试源必须报不支持的分区，不虚构宿主事实（`TryCopy*` false 且 `count = 0`）；字段取值照原样发布，不把内容上界写成判定。
7. **跨半边界**：本工程不引用 `acr/` 的任何工程；`JobFactsBoundaryTests` 钉 `AEAssist4.sln` 不含 ACR 包、Core 与 Simulation 的 csproj 不含已删除的 `JobFacts` 工程、`acr/` 下没有对宿主源码工程的引用。

## 坑

- 硬依赖本机 `%AppData%\XIVLauncherCN\addon\Hooks\dev`（Simulator 的 ProjectReference），没有 Dalamud dev DLL 的机器跑不了。
- 给 `IRotationCallbackHost` 加成员不要用带默认值的参数：会静默绕开只重写无参 `OnExit()` 的实现。
- `Scheduling/CombatSchedulerTests.cs` 的帧都经 `CombatFramePublisher.TryPublish` 构造，不直接 `new CombatFrame`。
- 宿主的 `InternalsVisibleTo` 只覆盖 `AEAssist4.CombatRoutine.Tests`、`AEAssist4.CombatRoutine.Benchmarks`、`AEAssist4.Simulator`；ACR 侧测试不在名单里，需要的类型必须已经公开进 `HostTestKit`。

## `Assets/`

- `windurst-alexander-adds.json` — `WindurstAlexanderTargetRuleTests` 从内嵌资源回放：无倒计时的绝对防御不能被误判为过期，护盾移除后存活敌人恢复候选资格。

## DocsNets（五条，彼此独立）

测的是宿主仓库自己的文档有没有退化：扫描文本 + 白名单。每条都有"扫描面自检"（低于下限就红），不要删。

- `DocReferenceTests` — `file:NN` 引用：文件在不在、行号越界；标识符须落在标称行 ±15 行内（软，`DOC_REFERENCE_SOFT=1` 转硬）；裸 `:NN` 锚同一句点名的文件。
- `TermGlossaryTests` — 禁用词有没有回到活树。
- `SpecLanguageTests` — `openspec/specs/`：散文汉字占比 ≥0.6、Requirement/Scenario 形状、Purpose ≥50 字符。
- `AgentsTypeInventoryTests` — `src/` 下每个自带 `AGENTS.md` 的目录必须点名自己的全部顶层类型；前提是 file-scoped namespace。
- `DirectoryNavigationTests` — 本工程每个含直属 `.cs` 的子目录，都在最近祖先的 `AGENTS.md` 目录表里被点名。

## 验证

```powershell
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64

# 本机 vstest testhost 不可用 / 父进程 `%TEMP%` 对测试进程拒绝创建子目录时
# （`HostTestKit/Fixtures/TemporaryDirectory.cs` 会抛 `UnauthorizedAccessException`）：
$env:TEMP="G:\Work\AEAssist4\.tmp\ae4test"; $env:TMP=$env:TEMP
New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null
test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.exe -noColor
```

### 重生成契约面基线

`ContractsSurfaceTests` 在契约面变更后重写 `ContractsSurface.txt`（`AEAssist4.CombatRoutine.Contracts`），`JobPackContractsSurfaceTests` 重写 `JobPackContractsSurface.txt`（`AEAssist4.JobPack.Contracts`）：

```powershell
dotnet run --project test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 -- -explicit only -method '*RegeneratingTheBaselineWritesTheSameContent*'
dotnet run --project test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 -- -explicit only -method '*RegeneratingTheJobPackBaselineWritesTheSameContent*'
```

两份基线都是普通运行的**只读**断言：正常跑测试不会碰它们，只有上面两条 `-explicit` 会重写。改了 Contracts/Core 公开表面、`FrozenRotation` 集合、`CombatScheduler` 最终时刻语义或 DI 注册之后，整套都要跑；改了 `JobPack.Contracts` 的公开签名，还要同批改两个职业包与 `test/AEAssist4.HostTestKit/TestJobPack.cs`。

## 同级工程

- `AEAssist4.HostTestKit` — 公开的测试面（harness 与夹具），宿主与 ACR 测试都引用它。
- ACR 侧场景/Planning/生命周期门禁在 `acr/test/AEAssist4.CombatRoutine.AcrTests`；保真与基准在 `acr/test/`，见 `acr/AGENTS.md`。
