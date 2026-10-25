## Why

热键行为的声明面现在只能"指向已登记的 flow"，两个问题卡在这里：

**1. 声明式表达不了要读帧才能定的目标。** `PriorityRequestTemplate.Target` 是冻结的纯值 `ActionTarget`，`ActionTargetKind` 只有静态形式（`RotationValues.cs:116`），宿主在 accept 时照 enum 查表（`ActionTargetResolver.cs:9`）。"给带负面 buff 的队友上光阴神的礼赞凯歌，Tank>Heal>DPS" 这类需求在模板里写不出来，作者只能借道 plan 的 step 回调——为一个按键动作买下 plan 的激活、步进、重试与终态状态机（`RotationPlanValues.cs:124`）。

**2. `BindingKind.Plan` 是伪需求。** plan 的步骤顺序、时机、资源都是 ACR 自己的判断结果；让外部按名字直接请求它，等于让外部绕过 resolver 的优先级逻辑来决定"现在该打哪段序列"。外部能做的应当是**设置一种偏好**，由 ACR 读偏好后自己决定何时请求 plan。时间轴侧尤其明显：`NamedPlanRequestAction` 让一份外部 JSON 能直接点名 ACR 的序列（`TimelineActions.cs:13`）。

两件事一起收：把"外部命名 plan"整条链删掉，同时给热键补上"读帧自定义"这一档，让简单的继续简单、复杂的才写代码。

## What Changes

- **BREAKING** 删除 `BindingKind.Plan` 及整条外部命名 plan 的链：`PlanBinding`、`Rotation.PlanBindings`、`ICombatRoutineService.InvokeNamedPlan`、时间轴 `NamedPlanRequestAction`、freeze 期对 `PlanBinding.Request.PlanKey` 的校验。外部（热键 / 按钮 / 时间轴 / 数据文件）不再能按名字请求 plan。
- 新增 `BindingKind.Mutation`：`Binding.Name` 指一个已声明的 `NamedSettingMutation.Key`，派发即 `ApplyMutation`。这是"外部设置偏好"的声明式形式，与时间轴已有的 `SettingMutationAction` 同一套语义（`CombatRoutineService.cs:186`）。
- `NamedCommandResult` 增加 `Execute(ActionIntent)`：command handler 可读帧、自算目标、提交一个 catalog-backed intent。**热键绑到已声明的 command 就是"自定义热键行为"**；返回 `Completed` 表示"故意什么都不做"（打日志、发 IPC、改事实）。这是唯一新增的"能提交动作的代码路径"，不增加第四种 binding kind。
- 宿主把 command 返回的 intent 包装成一条 `Forced` 优先级的请求（宿主默认 TTL 与打断策略），走与声明式模板**同一条**提交路径——不新增第二条提交路径。
- 保留 `NamedCommandResult.RequestPlan`：handler 是 ACR 自己的代码，按自己的 plan key 请求 plan 是 ACR 内部决定。被禁的是**外部数据/名字 → plan key**，不是"ACR 代码触发自己的 plan"。
- `RotationHotkey` 增加 `IconId`（`uint`，0 表示由 binding 指向的动作推图标）与 `CombatOnly`（默认 `true`，即现有语义）。`CombatOnly=false` 的热键在战斗外也可派发，且**只允许绑 `Command` 或 `Mutation`**——这样战斗外永远不会提交动作。
- 宿主对同一热键的两次**成功派发**施加不小于 1 秒的最小间隔（含长按 repeat）；作者声明的 repeat 参数只能把这个间隔拉长，不能缩短。
- 修订 `combat-routine-hotkeys` 里"不得绑定 callback / arbitrary intent"那条：现在可以绑**已声明的** command，但热键声明本身仍是纯值、仍在 freeze 期校验名字。

## Capabilities

### New Capabilities

无。

### Modified Capabilities

- `combat-routine-hotkeys`：绑定种类（删 `Plan`、加 `Mutation`）、command 可返回 intent、1 秒最小派发间隔、`CombatOnly`、`IconId`；"不得绑 callback"改成"可绑已声明的 command"。
- `combat-routine-plans`：NamedPlan 请求路径删除；改为"plan 只由 ACR 内部代码（resolver / command handler）请求，外部数据不得命名 plan"。
- `combat-routine-control-panel`：Button 的绑定种类同步（删 `Plan`、加 `Mutation`）。
- `combat-routine-encounter-timeline`：加载期校验名单删掉 plan 名；批量 action 的典型组合删掉 `NamedPlanRequestAction`。
- `combat-routine-rotation-loading`：`Rotation.Freeze()` 的交叉校验随绑定种类改动。
- `combat-routine-priority-requests`：新增"command 返回的 intent 由宿主按默认策略包装为 forced request"。

## Impact

**契约（`AEAssist4.CombatRoutine.Contracts`）**：`BindingKind` 去一加一；`NamedCommandResult` / `NamedCommandOutcome` 增加 `Execute`；`RotationHotkey` 增加两个字段；删 `PlanBinding`、`NamedPlanRequestAction`、`Rotation.PlanBindings`。ABI 面有增减，`CombatRoutineContracts.AbiMajor` 是否递增见 design。

**宿主（`AEAssist4`）**：`BindingDispatcher`（`Plan` 分支换 `Mutation`）、`CombatRoutineService`（时间轴 action 分派与校验名单、command intent 的请求包装）、`CombatScheduler` / `ICombatRoutineService`（删 `InvokeNamedPlan`）、`RotationUiService`（绑定白名单、1 秒保底、`CombatOnly` 门控）、`Rotation`（`Freeze()` 交叉校验）、`TimelineActions` / `TimelineJsonReader` / `TimelineInterpreter` / `EncounterTimelineLoader`。

**Demo（`AEAssist.ACR.Demo`）**：`BardPlans` 去掉 `Bindings`；三个指 plan 的热键改写；`hotkey.wardens-paean` 从声明式模板改成 command handler，作为"读帧选目标"的参考实现。

**测试与文档**：约 9 个既有测试文件受影响（`HarnessRotation`、`RotationUiTests`、`CombatRoutineHotkeysTests`、`HotkeyInvocationTests`、`BardInteractiveTests`、`EncounterTimelineLoaderTests`、`ProductionAuthoringPhaseEightTests`、`BardScenarioController`、benchmarks）；`src/AEAssist.ACR.Demo/AGENTS.md`、`docs/combat-routine-package-authoring.md`、`docs/combat-routine-timeline-format.md` 需同步。

**不在本次范围**：热键图标面板与绑定设置界面的渲染（本次只定契约字段）；声明式的"按条件筛目标"（本次用 command handler 满足，见 design）。
