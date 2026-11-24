# CombatRoutine — ACR 的宿主编排

命名空间 `AEAssist4.CombatRoutine`；动作出口 `CombatScheduler.Submit`，每帧唯一入口 `CombatRoutineFrameCoordinator`（优先级 5）。

## 本目录顶层类型

- `CombatRoutineModule` — 三个开关 + `SegmentedTabs` 两页签；`Update()` 只做热键录制判活 `TickHotkeyRecording`，不是 `IFrameworkUpdate`。
- `RotationPanel` — `DrawUser` / `DrawDeveloper` 两个面。
- `AcrComponentRenderer` — `internal static` 声明式控件渲染（`DrawComponents` / `DrawOne`）。
- `HotkeyFormatter` — `internal static`：`Format`（缩写 `C`/`S`/`A`）、`Describe`（全称 `Ctrl`/`Shift`/`Alt`）、`KeyName`；未识别键码 `0x` + 两位十六进制。

## 直属子目录

- `Scheduling/` — 调度、plan、lane、提交门与 attempt ledger，见 `Scheduling/AGENTS.md`。
- `Rotation/` — ACR 包的发现、加载、回调门控与重载。
- `Timeline/` — 外部 JSON 时间轴：加载、校验与解释；`CombatTimelineService`（`TimelineSchedule` 快照）、`CombatTimelineProvider`（`ICombatTimeline` 只读面）。
- `Targeting/` — 帧采样发布、目标锁定与 `Selection/` 的目标准入法则。
- `Ui/` — 作者 UI 声明的宿主实现。
- `Diagnostics/` — `CombatRoutineDebugStateProvider` / `PlayerStatsDebugStateProvider` / `ActionPotencyDebugStateProvider`（`verdicts` / `stats` / `actions`；前者关着 `false`）、`IWorldProbe` / `WorldProbe` / `WorldProbeLines`（`WORLD` 行）。
- `Hosting/` — `CombatRoutineHostAbilitiesFacade`：五个纯值门面，`IClock` 必填，`Log` 每包 20 条/秒，Dispose 后抛 `ObjectDisposedException`。
- `Hotkeys/` — `CombatRoutineHotkeys`（`[Service]`，不是 `IFrameworkUpdate`）、`HotkeyCapture`。
- `Timing/` — `CombatRoutineClockProvider`：把 `IComputeClock` 的微秒读数暴露成 ACR 的 `ICombatRoutineClock`，只服务规划器搜索预算。不能用 `IClock`：只随 `world.Advance()` 走，搜索内读数恒定 ⇒ `PlanDeadline` 不到期、`stop=Exhausted`（`--ai-run` 实测变慢、决策不变）；`ClockPrecisionTests` 钉住构造类型。

## 约定

1. 每帧入口只有 `CombatRoutineFrameCoordinator`，唯一例外 `RotationOverlayRenderer`（优先级 7）；不挂第二个 `IFrameworkUpdate`。
2. 调度链时间只来自帧；帧外 stop / reload / 换 scope 用 `CombatScheduler._lastFrameMs`，不用 `IClock` 或 `Environment.TickCount64`。
3. 执行门更早返回：`ObserveScope`…`LastFrame` 先发生、`RunLifecycle` 后即返回，`OnUpdate` 不调；四输入 `IsEnabled`、`IsDead`、`IsBetweenAreas`、`_auras.IsPlayerOccupied()`。
4. 热重载在框架线程同步等待（裸 `await Task` 是编译错误）；ImGui 按钮回调不复用本帧快照（ALC 卸载后失效）。
5. `ExpectedKind` 必须覆盖 `UiControlKind` 的全部值，`DrawOne` 的 switch 同步补分支，否则控件静默不画。
6. 热键：`Observe` 先于 `IsRecording`；录制期照调 `EvaluateHotkeys` 但回调换 `static _ => false`；修饰键不算主键；`Esc` 先判；冲突只提示；`reloadRequested` 后当帧 `return`；`IsFocused` 恒真。

## Rotation：包生命周期

- 整目录全有或全无：任一步失败走同一清理路径返回 null，映射 `InvalidDefinition`。
- 重载 break-before-make：先关旧会话（拒新回调 → drain → 投递 `Exit` → 释放 package root → `ALC.Unload`）再读新 DLL。
- session 先注册进 `PackageInvocationRegistry` 再碰 package 代码；释放闭包里 `context.Unload()` 一定执行。
- `_sessions` / `_records` 只整体换（`Interlocked.Exchange` + `Volatile`）；就地增删会让 `Snapshot` 抛 `InvalidOperationException`。
- 补投走 `OnExitForFailedSelection()`：普通 `OnExit` 被 faulted 吃掉；不合并成 `OnExit(bool)`（默认值参数绕开只重写无参的那份）。
- 加载期只校验 package id（无 ABI 门禁）；重载入口三个：ImGui 按钮、首帧、切职。`AcrRootDirectory`：开发布局（`Output/<配置>/AEAssist4`）取父 + `ACR`，真机（`...\plugin\AEAssist4`）取上两级 + `ACR`。

## Timeline：外部 JSON 时间轴

- 数据在宿主配置目录 `Timelines/{territoryId}/*.json`（回退 `Timelines/default/`），不在 ACR 包；`acrId` 选 rotation，ACR 只注册 mutation/command/hotkey/事实/变量；树阻塞、不提交。
- 加载期引用校验：mutationKey、command、hotkeyKey、变量名、fact 名、catalog 键须命中名单，否则整份拒；容量超限整次拒，不扩容、不截断。
- 三值纪律：缺数据一律 `Unknown`；空集合不是缺失（`PartyCount` / `HostileCount` / `EntityExists` 按 0）；来源没报告分区则整帧不发布。
- `Publish` 是缓存重置点与唯一校验点：编译全树 → 校验规模、形状、变量已声明 → 通过才覆盖，失败留上一份。每帧顺序：`SetPaused` → 按需 `Publish` → `Tick` → `DrainDispatched`。
- 节点纯值、状态是数组：DFS 前序扁平数组，子节点不连续，下标查 `_childIndices`。阻塞叶：`wait` 按帧、`delay` 按轮，仅有限循环翻轮复位 `_firedFrame`（`delay(0)` 的 `times: 3` 同帧可派发三次）；`times: 0` 不清标记。
- 命名事实是上一帧的值；`ResetRun` 是唯一换 generation 点。时间轴由 `CombatRoutineService` 挑：场景 → `acrId` → 本会话临时选择。

## Targeting：帧发布

- `TryPublish` 分段固定：换缓冲 → 窗口 → 两个 generation → 帧头 → 记忆 → 事件 → 玩家 → 实体/小队/状态 → 动作 → 量谱 → 默认值 → 复查 generation → 索引 → `OnPublished`。
- 跳帧整帧生效、回调不执行（玩家非法、拷贝失败、溢出、采样失败、generation 变）；事件窗口无条件推进；量谱结构非法只丢分区；事件批永不跳帧（翻成 `CombatEventBatch.Loss`）。`OnPublished` 在 callback 之后，抛异常则下帧重发。
- 切片只在当前 callback 内有效（两台缓冲隔一帧复用）；`ConfigureActions` 按 key 稳定排序，排序即槽位顺序，超容量直接抛。
- 目标记忆只认用户观测（`Origin == User`、ObjectId 非零、类别可识别）；territory/session 变则三槽全清。`Resolve` 只读当前帧，错误码只有 `TargetMissing` / `TargetUnavailable` / `InvalidTarget`。
- `RunFrame` 先于时间轴与调度器调用 `ICombatFrameTargetSelector`；活动 ACR 经 `IAoeTargetingProvider` 给只读AoE建议（启用、未暂停/停止、无活动序列），写入 `CombatFrame.AoeTargeting` 供 resolver 绑定键与目标；非硬目标提交时经 MemApi 短暂描边；硬目标切换后更新本帧两个硬目标字段并经 `OnProgrammaticTargetSelected` 同步观察基线。
- `Targeting/Selection/` 的默认法则：`TargetSelection`（本体在 Contracts，两侧共用）、`HostileTargetAdmission`（意图折成待检 ObjectId，非敌对放行）、`TargetRejectionMemory`（562 短窗口，不记 566）。
- 强制点在 `IActionExecutionHost.Freeze`：倒计时只许当前选中目标（队友除外），其余只许敌对列表成员或当前目标；只否同一 ObjectId，绝不重选替代。
- `default(ResolvedActionTarget)` 的 `Kind` 与 `ObjectId` 都为 0；`default(TargetResolution)` 是"失败但 ErrorCode 为 None"，判成败用 `Succeeded`；`TryReadLiveEntity` 默认只扫 256 个实体。

## Ui：作者声明的宿主实现

- `RotationUiService.cs` / `RotationUiStore.cs` / `RotationUiSchema.cs` 是同一个类型的三个 `partial`；`Session` 是 `private` 嵌套 `partial`，加会话成员走 `IRotationUiSession`。
- 渲染器不直接写会话：值类走 `SetSetting` / `SetControl`，按钮类走 `IBindingDispatcher.Dispatch`，两条路都校验并落盘排队。
- `Freeze` 是每个新字段的抄写网（`UiControl.DescriptionKey` / `SectionKey`、`RotationUi.Presets` / `Panes`、`RotationHotkey.IconFile` / `IconId` / `IconActionId`），漏一行就看不到它。
- 图标解析只有一份：`Ui/HotkeyIconResolver`（`IconFile` → `IconId` → `IconActionId` → 绑定反查 `CanonicalId`），面板热键页与浮层窗格都走它；格子外观只有 `Framework/Windows/HotkeyIconSkin`。
- 图标声明与动作 id 可按会话缓存；`IMemApiIcon` 借出的 wrap 与句柄只在当前绘制帧有效，图标、边框与充能贴图都要用前重取，取不到下帧再试。
- 说明性文字只走 tooltip：`UiTooltip.ForLast`。键位角标走 `HotkeyFormatter.Format`（`C`/`S`/`A`），tooltip 全称走 `Describe`。
