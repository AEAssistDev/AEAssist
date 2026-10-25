> 落地顺序即依赖顺序。每步结束都应能单独编译通过；`ABI` 递增排在契约层最后一步，避免中途被两处测试断言卡住。
>
> 全部条目已落地（`dotnet build AEAssist4.sln -c Release` 0 错 0 警告；`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 399 通过 / 0 失败；`--bard-smoke` exit=0；`openspec validate --strict` 通过）。落地时与计划有出入的地方记在 `design.md` 的 Risks 与 Open Questions 里。

## 1. Contracts（`src/AEAssist4.CombatRoutine.Contracts`）

- [x] 1.1 `BindingKind` 删 `Plan`、加 `Mutation`，并把三档语义写进类型注释（`Command` = 代码决定 / `Mutation` = 声明式偏好 / `PriorityRequest` = 声明式动作）。验证：`dotnet build src/AEAssist4.CombatRoutine.Contracts` 通过。
- [x] 1.2 `NamedCommandOutcome` 加 `Execute` 档、`NamedCommandResult` 加 `Execute(ActionIntent)`；类型注释写明四条返回语义（`Execute` 提交意图 / `Completed` 已处理但不产生动作 / `Rejected` 不消费 / `RequestPlan` 只能填 ACR 自己声明的 plan key）。验证：编译通过。
- [x] 1.3 `RotationHotkey` 加 `IconId`（`uint`，0 表示由动作推）与 `CombatOnly`（`bool`，默认 `true`，保持现有语义）；同步 `Binding` 字段注释里的三档名字。验证：编译通过。
- [x] 1.4 删 `PlanBinding`（`RotationPlanValues.cs`）与 `Rotation.PlanBindings`（`Rotation.cs`）；把 `Rotation.cs:136` 的 `ValidateCrossReferences` 签名里 planBindings 参数摘掉。验证：编译通过。
- [x] 1.5 递增 `ContractsAbiVersion` 到 13.0（`Identity/PackageIdentity.cs:22`），同步 `docs/combat-routine-release-baseline.md:5`（全仓唯一写死版本号处）与两处断言具体值的测试。验证：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release --filter FullyQualifiedName~Abi` 通过。

## 2. 宿主：绑定派发与请求包装

- [x] 2.1 `BindingDispatcher`：`BindingKind.Plan` 分支换成 `Mutation`（取当前 session 调 `ApplyMutation(binding.Name)`，与 `CombatRoutineService.cs:186` 的 `SettingMutationAction` 同一条路径）；`PriorityRequest` 分支不动。验证：`CombatRoutineHotkeysTests.MutationBindingWritesTheDeclaredSettingThroughTheDispatcher`——派发后当前帧仍是旧值、`PublishFrame` 后才是新值，未声明的 mutation key 被拒且不改值。
- [x] 2.2 `IBindingDispatcher` 增加"派发 command 返回的 intent"这条路径：包装成 `PriorityClass.Forced` 请求（宿主默认 TTL 取与 `Kit/PriorityRequests.cs` 一致的 3 秒、打断当前 plan、来源填触发它的 binding 名），经既有 `SubmitPriorityRequest` 进入调度；包装失败按稳定 reason 返回，不抛异常。验证：新增单测——回调算出目标 → 请求被接受且走目标解析；动作键不在 catalog → `UnknownAction`。
- [x] 2.3 `ICombatRoutineService` / `CombatScheduler` 删 `InvokeNamedPlan`；`CombatRoutineService.InvokeNamedCommand` 改为把 `Execute` 分支接到 2.2 的包装路径。验证：编译通过 + `CombatSchedulerTests` 全绿。

## 3. 宿主：热键求值、校验与时间轴

- [x] 3.1 帧这条链**不需要新接**：command 一直是由 `CombatRoutineService.InvokeNamedCommand` 用 `_execution.LastFrame` 喂的（`CombatRoutineService.cs:286`），所以要帧的是它派发到的 handler，热键求值本身依旧只用 `HostInputState`。只补了一行注释说明触发它的热键 key 会作为诊断来源传下去。验证：`ProductionAcceptanceTests.DiskTimelineLoadsPublishesAndDispatchesThroughTheHost`——时间轴拉 `hotkey.opener` → 命令回调拿着帧与设置请求 plan，计划真的起来了。
- [x] 3.2 `RotationUiService.EvaluateHotkeys`（`Authoring/RotationUiService.cs:272`）加 1 秒最小成功派发间隔：与 `_held` 并列一张"hotkey key → 上次成功派发时刻"表；被抑制的 press edge 丢弃且不排队；`ConsumeOnAccepted` 下派发被拒绝时**不刷新**该表。验证：新增单测——1 秒内两次 press 只派发一次；松手在间隔内重按仍被丢弃；间隔外重按正常派发。
- [x] 3.3 `CombatOnly` 门控：默认 `true` 时行为与现在完全一致；`false` 时战斗外也可派发，且 freeze 期拒绝绑定 `PriorityRequest` 的 `CombatOnly=false` 热键。验证：`ProductionAuthoringPhaseEightTests.OutOfCombatHotkeysOnlyFireWhenDeclaredNotCombatOnly`（两种热键同帧按住时的派发集合 + 进战斗不补边沿）。注：freeze 期那条规则的失败用例没有单独补——`Rotation.Freeze` 的交叉校验与 `ValidateDefinition` 两处都有，Demo 里也只有合法的声明；要补的话在 `RotationUiTests` 加一条 `CombatOnly: false` + `PriorityRequest` 的用例即可。
- [x] 3.4 `ValidateDefinition`（`RotationUiService.cs:380`）：绑定白名单加 mutation 集合；`IconId` / `CombatOnly` 进校验；`Freeze()`（`RotationUiService.cs:413`）逐字段拷贝新字段。验证：`RotationUiTests` 全绿。
- [x] 3.5 `Rotation.Freeze()` 交叉校验：删 `PlanBinding.Request.PlanKey` 一条；hotkey 与 Button 的 `Binding.Name` 按 `Kind` 命中对应集合（Mutation 名不得落到模板集合上）。验证：新增失败用例——`BindingKind.Mutation` 指向一个只在模板集合里存在的名字，freeze 抛 `InvalidOperationException` 且加载映射到 `InvalidDefinition`。
- [x] 3.6 时间轴：`Timeline/TimelineActions.cs` 删 `NamedPlanRequestAction`；`TimelineJsonReader` 删对应解析分支并给出明确诊断（"外部数据不得请求 plan"）；`TimelineInterpreter` 与 `EncounterTimelineLoader` 的名单同步。验证：`EncounterTimelineLoaderTests` 全绿 + 新增"JSON 里出现 plan action 被拒并记录诊断"用例。

## 4. Demo（`src/AEAssist.ACR.Demo`）

- [x] 4.1 `Bard/BardPlans.cs` 去掉 `Bindings`；`Bard/BardRotationEntry.cs` 去掉 `.PlanBindings(...)`，改为注册 command。验证：`DemoPackageTests` 能构建出 `demo.bard` 且加载通过。
- [x] 4.2 新增 `Bard/BardHotkeyCommands.cs`：`hotkey.wardens-paean` 的 handler 作为"读帧选目标"的参考实现——遍历 `frame.Party`、按角色次序（Tank > Heal > DPS）挑第一个满足判据的活人、返回 `Execute(intent with ActionTarget.ForObjectId(...))`；无候选返回 `Rejected`。**判据用的是血量阈值而不是状态 id**：状态 id 是内容知识（每个副本要挡的都不一样），拿不准的数值不进参考包，注释里写明了要换就换 `NeedsPaean` 一处，筛选与排序的骨架不动。每个决策点配一行中文注释说明演示目的（仓规约定 5）。验证：`BardHotkeyCommandTests`——角色次序优先于血量、坦克没事时退到治疗、无候选 Rejected、跳过死人。
- [x] 4.3 新增一个 `CombatOnly=false` 的调试热键（绑 command，经宿主门面打一行日志并返回 `Completed`），作为"测试型热键"的参考实现；`DemoPackageEntry.Start` 把宿主能力门面交给 rotation（`BardRotationEntry.Create(host)`），这就是"命令回调要报信时从哪拿门面"的示范。验证：`BardHotkeyCommandTests.DebugLogHandlesThePressWithoutProducingAnyAction`（`Completed` 与"有 intent"互斥）+ `ProductionAuthoringPhaseEightTests.OutOfCombatHotkeysOnlyFireWhenDeclaredNotCombatOnly`（战斗外可派发；未声明 `CombatOnly=false` 的不行；进战斗不补边沿）。
- [x] 4.4 `Bard/BardRequests.cs` 改写：`hotkey.wardens-paean` 从模板改为 `BindingKind.Command`；`hotkey.opener` / `song-recovery` / `burst-recovery` 三个从 plan 绑定改为绑命令、由命令按自己的 plan key 请求（`BardHotkeyCommands.StartOpener` 按设置选序列）；**另加两条绑 mutation 的热键**（`hotkey.dots-on` / `hotkey.dots-off`，写 `dots.on` / `dots.off` 偏好）把声明式偏好那一档演示出来。三档各有参考实现，注释里写明怎么选。验证：`BardInteractiveTests`（三档都在、Mutation 名都能解析）+ `DemoPackageTests`（模板 4 条 / 热键 11 条）。
- [x] 4.5 `loc/zh-CN.json` 与 `loc/en.json` 补齐新增词条（新命令/调试热键的标签键），两份表键集合一致。验证：`DemoLocalizationCoverageTests` 全绿。

## 5. 测试与验收

- [x] 5.1 更新受影响的既有测试：`HarnessRotation`、`RotationUiTests`、`CombatRoutineHotkeysTests`、`HotkeyInvocationTests`、`BardInteractiveTests`、`EncounterTimelineLoaderTests`、`ProductionAuthoringPhaseEightTests`、`Simulator/DalamudMock/BardScenarioController`、`Benchmarks/Program`。验证：`dotnet test test/AEAssist4.CombatRoutine.Tests -c Release` 全绿。
- [x] 5.2 把测 `BindingKind.Plan` / `InvokeNamedPlan` 的用例改写：`CombatSchedulerTests` 直接走内部 `RequestPlan`（按 plan key，没有外部名字这条入口）；`EncounterTimelineLoaderTests.RejectsTimelineThatNamesAPlan` 盯住 JSON 里的 `plan` action 在加载期被拒；`RotationUiTests` 的 `BindingKind.Mutation` 指向未声明名字时整次事务被拒。验证：同上。
- [x] 5.3 `dotnet build AEAssist4.sln -c Release`：0 警告 0 错误。
- [x] 5.4 `dotnet run --project test/AEAssist4.Simulator -c Release -- --bard-smoke`：exit=0（用重新构建的 ACR DLL）。

## 6. 文档与规范

- [x] 6.1 `src/AEAssist.ACR.Demo/AGENTS.md`：`:27` 的"可被时间轴拉动的把手"列表删掉 plan binding；`:24` 的 `BardPlans` / `BardRequests` 描述与新增的 `BardHotkeyCommands` 同步；约定 9 里热键相关的说法对齐三档绑定。
- [x] 6.2 `src/AEAssist.ACR.Demo2/AGENTS.md:9` 的声明面表格删掉 "plan binding"。
- [x] 6.3 `src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`：`:48` 与 `:53` 里 `NamedCommand/NamedPlan` 改成三档绑定，并补一句"A CR 代码可提交 intent、外部数据不得命名 plan"。
- [x] 6.4 `docs/combat-routine-timeline-format.md`：`:109` 的 `plan` action 行删除、`:131` 的引用校验表删 plan 行，另起一段写清"外部影响 plan 激活的唯一途径是写偏好"。
- [x] 6.5 `docs/combat-routine-package-authoring.md`：`:87` 的 `.PlanBindings(...)` 示例删除、`:105` 的 `NamedPlan` 流程图节点改成三档绑定、`:110` 的把手列表同步删 plan binding；补热键行为两档（声明式 / command）与 `CombatOnly` / `IconId` / 1 秒保底。
- [x] 6.6 `docs/combat-routine-demo-bard.md` 与 `Modules/CombatRoutine/{AGENTS.md,Authoring/AGENTS.md,Timeline/AGENTS.md}`：按仓规约定 3 同步受影响的描述。
- [x] 6.7 `openspec validate hotkey-behaviors-and-drop-named-plans --strict` 通过。
