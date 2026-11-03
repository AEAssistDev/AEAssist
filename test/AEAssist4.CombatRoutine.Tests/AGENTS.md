# AEAssist4.CombatRoutine.Tests — 战斗循环的跨层门禁

契约程序集有没有漏出委托、真 ACR DLL 在生产装配下能不能被回收卸载。引用真实的 `AEAssist.ACR.BardAI` 包、真实的 `AEAssist4.Simulator` 与 `AEAssist4.Simulation`、以及训练器工程；xunit.v3，用 `InternalsVisibleTo` 够到 internal 类型。

ProjectReference：Contracts、Core、ImGuiEx、BardAI、Simulator、Simulation、Trainer。

## 目录（直属子目录）

- `Assets/` — 夹具 JSON：`broken.loc.zh-cn.json`、`benchmark-profile.json`
- `Authoring/` — 设置读取、帧查询、意图、resolver 命名、AOE 几何、本地化覆盖、热键输入
- `Bard/` — 诗人核心规则/爆发/起手/复唱反查、模拟器场景、AI 包阈值、训练器 objective 与特征、FFLogs 重放、boss 轴契约、观测 → `PlannerState` 的投影（`BardProjectionTests`）；首动作 token 的路由、落地与**消费**在 `PlanFirstIntentTests`（`AConsumedStepIsNotSignedAgainOnTheNextFrame` 必须用长视界 + 跨过一整格 GCD，否则会被"越过视界"/"GCD 未就绪"两条无关判据盖成假绿）；**方案覆盖率**的永久读数在 `PlannerCoverageTests`（`PlanAttempts == PlansAdopted + EmptyPlanAttempts` 是主判据，`PlanAttempts <= frames` 只是补充——后者在"每条 lane 各记一次"的变异下照样通过，实测 416 < 600）
- `Contracts/` — 契约反射快照、ABI 边界、发布器故障、21 职业量谱映射
- `Dataset/` — 训练器 `Dataset/` 与 `Fflogs/` 的跨层门禁
- `DocsNets/` — 五条文档/规格网
- `Export/` — `PolicyBundle` 的可拒绝性
- `Fixtures/` — 共用夹具（`internal`，两处以上才搬）
- `Harness/` — 无头夹具与替身（`HeadlessCombatHarness` 一族）
- `Hosting/` — 线程、每帧管线、宿主服务面、时间轴解释器
- `Lifecycle/` — 包会话、ALC 回收、生产验收
- `Scheduling/` — 决策管线、窗口、时间来源、暂停线性化、优先请求
- `Ui/` — `RotationUi*` / `Hotkey*` / `Overlay*` / `CustomUiTab*` / `ImGuiEx*`

## 直属类型（44 个测试类）

- 世界与模拟器：`SimulatedCombatWorldTests`、`SimulatedCombatWorldTimelineTests`、`SimulatedActionKeyTableTests`、`SimulatedActionLedgerTests`、`SimulatedBardEffectDataTests`、`SimulatedCountdownTests`、`SimulatedGaugeEffectTests`、`SimulatedGaugeRuleTests`、`SimulatedPartyModelTests`、`SimulatedSkillTableTests`、`BardSmokeCheckTests`、`SimulatorArgumentTests`、`SimulatorLevelArgumentTests`
- Debug RPC：`DebugRpcAuthTests`、`DebugRpcCombatSectionsTests`、`DebugRpcEndToEndTests`、`DebugRpcHttpTests`、`DebugRpcProjectionTests`、`DebugRpcRuntimeSectionTests`、`DebugRpcSchedulerSurfaceTests`、`DebugRpcSettingsTests`、`DebugRpcStatsSectionTests`、`DebugRpcThreadAffinityTests`、`DebugVerdictRegisterTests`
- 时钟、约束与反例：`ClockPrecisionTests`、`ComputeClockTests`、`BardConstraintWiringTests`、`PlanConstraintSourceTests`、`EventLedgerCounterexampleTests`、`TargetLifecycleCounterexampleTests`
- 设置与界面：`OrderedListEditTests`、`OverlayGridTests`、`OverlayLayoutEditTests`、`OverlayLayoutReconcileTests`、`OverlayLayoutSessionTests`、`SettingPresetTests`、`DefaultsResetTests`、`UiSectionsTests`、`StepFormattingTests`、`SchedulingPolicyHintTests`、`PlanProgressSequenceTests`、`LogKeyPeriodicGateTests`、`HostAbilitiesClockTests`、`RecycledTargetIdentityTests`

## 横向不变量

1. `xUnit1051` / `xUnit1031` / `xUnit2013` / `xUnit2029` 在本工程是编译错误。
2. 无头进程没有 ImGui context：真 ImGui 调用是进程级访问违例；判据只落在纯函数、纯数据、订阅表与 IL 上。
3. `[Collection("CoreLogger Dalamud sink")]` 里的类不能并行：`ProductionAcceptanceTests`、`SimulatorBardScenarioTests`、`RotationUiTests`、`OverlaySimulatorWiringTests`、`OverlayHotkeyInvocationTests`、`DebugRpcEndToEndTests`、`DebugRpcSettingsTests`、`AiBardCombatRunTests`、`WorldProbeBardLinesTests`——都碰进程级日志双写目标，撞上就是假红。碰 `SetDalamudLog` 的测试必须进这个 collection。
4. `--no-build` 有两个输出目录（`bin/x64/Release/`、`bin/Release/`）：加 `-p:Platform=x64`，否则读到上一份 DLL。
5. "作者能读到的事实"两侧都落测试：Contracts 侧钉读不到（`null`/`false`），BardAI/Core 侧钉真实判决。
6. Snapshot 测试源必须报不支持的分区，不虚构宿主事实（`TryCopy*` false 且 `count = 0`）；字段取值照原样发布，不把内容上界写成判定。

## 坑

- 硬依赖本机 `%AppData%\XIVLauncherCN\addon\Hooks\dev`（Simulator 的 ProjectReference），没有 Dalamud dev DLL 的机器跑不了。
- 给 `IRotationCallbackHost` 加成员不要用带默认值的参数：会静默绕开只重写无参 `OnExit()` 的实现。
- `Scheduling/CombatSchedulerTests.cs` 的帧都经 `CombatFramePublisher.TryPublish` 构造，不直接 `new CombatFrame`。
- `Bard/SimulatorBardScenarioTests.cs` 的前提是 BardAI 包先构建并铺进 `bin/ACR`。

## `Assets/`

- `broken.loc.zh-cn.json` — 故意写坏的 zh-cn 文案（`JsonDocument.Parse` 必抛），内嵌进测试程序集给 `ProductionAcceptanceTests` 当翻译表；`WithCulture="false"` 必须留着，不要补成合法 JSON。
- `benchmark-profile.json` — 只有 `ProductionAcceptanceTests` 读 `alcCyclesPerFixture`（值 3），从仓库源路径读，不在输出目录；发布门禁的性能基准读 `Benchmarks/Assets/benchmark-baseline.json`。

## DocsNets（五条，彼此独立）

测的是仓库自己的文档有没有退化：扫描文本 + 白名单。每条都有"扫描面自检"（低于下限就红），不要删。

- `DocReferenceTests` — `file:NN` 引用：文件在不在、行号越界；标识符须落在标称行 ±15 行内（软，`DOC_REFERENCE_SOFT=1` 转硬）；裸 `:NN` 锚同一句点名的文件。
- `TermGlossaryTests` — 禁用词有没有回到活树。
- `SpecLanguageTests` — `openspec/specs/`：散文汉字占比 ≥0.6、Requirement/Scenario 形状、Purpose ≥50 字符。
- `AgentsTypeInventoryTests` — `src/` 下每个自带 `AGENTS.md` 的目录必须点名自己的全部顶层类型；前提是 file-scoped namespace。
- `DirectoryNavigationTests` — 本工程每个含直属 `.cs` 的子目录，都在最近祖先的 `AGENTS.md` 目录表里被点名。

## 验证

```powershell
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64

# 本机 vstest testhost 不可用 / 父进程 `%TEMP%` 对测试进程拒绝创建子目录时
# （`Fixtures/TemporaryDirectory.cs` 会抛 `UnauthorizedAccessException`）：
$env:TEMP="G:\Work\AEAssist4\.tmp\ae4test"; $env:TMP=$env:TEMP
New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null
test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.exe -noColor
```

### 重生成契约面基线

`ContractsSurfaceTests` 在契约面变更后重写 `ContractsSurface.txt`：

```powershell
dotnet run --project test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 -- -explicit only -method '*RegeneratingTheBaselineWritesTheSameContent*'
```

改了 Contracts/Core/BardAI 公开表面、`FrozenRotation` 集合、`CombatScheduler` 最终时刻语义或 DI 注册之后，整套都要跑。

## 同级：`AEAssist4.CombatRoutine.Benchmarks`

独立 exe，`CombatScheduler` 每帧热路径的手工基准：

```powershell
dotnet run --project test/AEAssist4.CombatRoutine.Benchmarks -c Release -- --output artifacts/CombatRoutineBenchmarks
```

只比每帧分配 `B/frame`，不比耗时：`overshoot > --min-absolute`(0.05) 且 `actual > 基线 × (1 + --max-regression/100)`(20) 才算回归；基线 `Assets/benchmark-baseline.json`（14 档，从仓库源路径读），profile 增删后跑 `--update-baseline`，集合对不上就红。退出码 0 达标 / 1 超阈值或基线缺失 / 2 用法或格式错误。

`replan high-pressure frames` 这一档量的是**规划器在线重规划**的帧耗时（`BardPlannerBridge` + `BardObservation` + 真计算时钟，60 fps），报告里单列高压帧 p99/max 与无方案率（`IScenarioReport` / `IScenarioFrameClass`）。它的 `B/frame` 与环境速度强相关（每次搜索跑多少节点由时钟决定），**已在 `SpeedBoundProfile` 里排除出分配门禁**——拿它当阈值等于用机器速度当门禁。其余 13 档的分配门禁语义不变。
