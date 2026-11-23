# AEAssist4.CombatRoutine.Tests — 宿主的跨层门禁

契约程序集有没有漏出委托、宿主每帧管线与线程、生命周期与 UI。诗人/机工场景与 Planner 内核门禁在 `acr/test/AEAssist4.CombatRoutine.AcrTests`；两边共用 `test/AEAssist4.HostTestKit` 的公开夹具。

本工程的测试只测业务行为：给产品喂输入，断言它吐出的决策、动作、状态、数值与错误；判定口径见 `docs/conventions/testing.md`。

ProjectReference：Contracts、Core、ImGuiEx、HostTestKit、Simulator、Simulation。宿主源码一律走 `HostTestKit` 公开面，本工程不再靠 Core 的 `InternalsVisibleTo`；职业包 ABI 经 Simulation 与 Core 的引用间接可见，本工程不直接引 `acr/`。

## 目录（直属子目录）

- `Assets/` — 夹具 JSON：`windurst-alexander-adds.json`（实际战斗的敌人状态、死亡变化与来源摘要）
- `Authoring/` — 设置读取、帧查询、意图、resolver 命名、AOE 几何、热键输入
- `Contracts/` — 契约帧数据与声明面冻结校验、应对轴解析、包注册表、21 职业量谱映射、目标选择
- `Hosting/` — 线程、每帧管线、时间轴解释器、目标准入与选靶、在线数据与敌人 AOE 记录
- `Scheduling/` — 决策管线、窗口、时间来源、暂停线性化、优先请求
- `Ui/` — `RotationUi*` / `Hotkey*` / `Overlay*` / `CustomUiTab*` / `ImGuiEx*`

## 直属类型

- 世界与模拟器：`SimulatedCombatWorldEventTests`、`SimulatedCombatWorldCoreTests`、`SimulatedCombatWorldTimelineTests`、`SimulatedActionLedgerTests`、`SimulatedCountdownTests`、`SimulatedPartyModelTests`
- 真机实体分类：`MemApiEntityClassificationTests` 走帧适配器，验证友方战斗 NPC 不计入范围覆盖，训练木桩仍可攻击。
- Debug RPC：`DebugRpcAuthTests`、`DebugRpcCombatSectionsTests`、`DebugRpcEndToEndTests`、`DebugRpcHttpTests`、`DebugRpcProjectionTests`、`DebugRpcRuntimeSectionTests`、`DebugRpcSchedulerSurfaceTests`、`DebugRpcSettingsTests`、`DebugRpcStatsSectionTests`、`DebugRpcThreadAffinityTests`
- 时钟、约束与反例：`ClockPrecisionTests`、`HostAbilitiesClockTests`、`TargetLifecycleCounterexampleTests`、`JobFactsBoundaryTests`
- 设置与界面：`OverlayLayoutReconcileTests`、`OverlayLayoutSessionTests`、`SettingPresetTests`、`PlanProgressSequenceTests`、`LogKeyPeriodicGateTests`、`RecycledTargetIdentityTests`

## 横向不变量

1. `xUnit1051` / `xUnit1031` / `xUnit2013` / `xUnit2029` 在本工程是编译错误。
2. 无头进程没有 ImGui context：真 ImGui 调用是进程级访问违例；判据只落在纯函数、纯数据、订阅表与 IL 上。
3. `[Collection("CoreLogger Dalamud sink")]` 里的类不能并行：`RotationUiTests`、`OverlayHotkeyInvocationTests`、`DebugRpcEndToEndTests`、`DebugRpcSettingsTests`、`WorldProbeBardLinesTests`——都碰进程级日志双写目标，撞上就是假红。碰 `SetDalamudLog` 的测试必须进这个 collection。
3b. `[Collection(JobPackRegistryCollection.Name)]`（`Contracts/JobPackRegistryCollection.cs`，`DisableParallelization = true`）里的类与世界其它测试**串行**：`JobPackCatalogTests`、`JobPackRegistryTests`、`JobGaugeMappingTests`。它们读写进程级 `JobPackRegistry`；`JobPackCatalogTests` 会把 HostTestKit 里所有 `IJobPack`（含占 Bard 的 `GaugeBoundsJobPack`）注册进去，与 `JobGaugeMappingTests` 的 21 职业遍历并行时"Bard 归谁"取决于赛跑。碰注册表的测试请进这个集合。
4. `--no-build` 有两个输出目录（`bin/x64/Release/`、`bin/Release/`）：加 `-p:Platform=x64`，否则读到上一份 DLL。
4b. **本工程不在 `acr/AEAssist.ACR.sln` 里**。只构建 ACR 解决方案、再对本工程 `dotnet test --no-build`，跑的是**上一份 DLL**——世界改过之后照样显示全绿。跑本工程前必须自己构建一次：

   ```powershell
   dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64
   dotnet test  test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --no-build
   ```

   2026-11-23 的 S1 状态落地换代与 C 归因通道两轮都踩过这个坑：门槛跑出 683/683，实际二进制是换代前的，两条世界语义断言（`SimulatedPartyModelTests.PartyWideBuffsMultiplyTheAlliesWhileSelfBuffsDoNot`、`SimulatedCombatWorldEventTests.EventsAtTheSameInstantAreConsumedAsOneBatchAndDamageCountsOnlyOnce`）一直是红的。
5. "作者能读到的事实"两侧都落测试：Contracts 侧钉读不到（`null`/`false`），Core 侧钉真实判决。
6. Snapshot 测试源必须报不支持的分区，不虚构宿主事实（`TryCopy*` false 且 `count = 0`）；字段取值照原样发布，不把内容上界写成判定。
7. **跨半边界**：本工程不引用 `acr/` 的任何工程；`JobFactsBoundaryTests` 钉包在冷启动的 Core 上下文里解析 `IJobPack` 时回到 Core 那个上下文、拿到同一份类型身份（`PackageResolvesTheJobPackAbiFromItsOwnColdCoreContext`）。

## 坑

- 硬依赖本机 `%AppData%\XIVLauncherCN\addon\Hooks\dev`（Simulator 的 ProjectReference），没有 Dalamud dev DLL 的机器跑不了。
- 给 `IRotationCallbackHost` 加成员不要用带默认值的参数：会静默绕开只重写无参 `OnExit()` 的实现。
- `Scheduling/CombatSchedulerTests.cs` 的帧都经 `CombatFramePublisher.TryPublish` 构造，不直接 `new CombatFrame`。
- 宿主的 `InternalsVisibleTo` 只覆盖 `AEAssist4.CombatRoutine.Tests`、`AEAssist4.CombatRoutine.Benchmarks`、`AEAssist4.Simulator`；ACR 侧测试不在名单里，需要的类型必须已经公开进 `HostTestKit`。

## `Assets/`

- `windurst-alexander-adds.json` — `WindurstAlexanderTargetRuleTests` 从内嵌资源回放：无倒计时的绝对防御不能被误判为过期，护盾移除后存活敌人恢复候选资格。

## 验证

```powershell
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64

# 本机 vstest testhost 不可用 / 父进程 `%TEMP%` 对测试进程拒绝创建子目录时
# （`HostTestKit/Fixtures/TemporaryDirectory.cs` 会抛 `UnauthorizedAccessException`）：
$env:TEMP="G:\Work\AEAssist4\.tmp\ae4test"; $env:TMP=$env:TEMP
New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null
test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.exe -noColor
```

## 同级工程

- `AEAssist4.HostTestKit` — 公开的测试面（harness 与夹具），宿主与 ACR 测试都引用它。
- ACR 侧场景/Planning/生命周期门禁在 `acr/test/AEAssist4.CombatRoutine.AcrTests`；保真与基准在 `acr/test/`，见 `acr/AGENTS.md`。
