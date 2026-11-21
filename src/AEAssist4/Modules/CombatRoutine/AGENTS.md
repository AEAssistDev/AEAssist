# CombatRoutine — ACR 的宿主编排

命名空间 `AEAssist4.CombatRoutine`。唯一动作提交出口是 `CombatScheduler.Submit`；每帧唯一驱动入口 `CombatRoutineFrameCoordinator`（优先级 5）。

## 本目录顶层类型

- `CombatRoutineModule` — 模块入口：三个开关 + `SegmentedTabs` 两页签；`Update()` 只做热键录制判活 `TickHotkeyRecording`，不是 `IFrameworkUpdate`。
- `RotationPanel` — `DrawUser` / `DrawDeveloper` 两个面。
- `AcrComponentRenderer` — `internal static` 声明式控件渲染（`DrawComponents` / `DrawOne`）。
- `HotkeyFormatter` — `internal static`：`Format`（缩写 `C`/`S`/`A`，给角标与日志）/ `Describe`（全称 `Ctrl`/`Shift`/`Alt`，给 tooltip）/ `KeyName`；未识别键码 `0x` + 两位十六进制。

## 直属子目录

- `Scheduling/` — 调度、plan、lane、提交门与 attempt ledger，见 `Scheduling/AGENTS.md`。
- `Rotation/` — ACR 包的发现、加载、回调门控与重载。
- `Timeline/` — 外部 JSON 时间轴的加载、校验与解释；`CombatTimelineService`（当前 `TimelineSchedule` 快照）与 `CombatTimelineProvider`（ACR 的 `ICombatTimeline` 只读面）。
- `Targeting/` — 帧采样发布、目标锁定与 `Selection/` 的目标准入法则（敌对列表、视线记忆）。
- `Ui/` — 作者 UI 声明的宿主实现。
- `Diagnostics/` — `CombatRoutineDebugStateProvider` / `PlayerStatsDebugStateProvider` / `ActionPotencyDebugStateProvider`（`verdicts` / `stats` / `actions`；`verdicts` 门控关着时返回 `false`）、`IWorldProbe` / `WorldProbe` / `WorldProbeLines`（`WORLD` 行）。
- `Hosting/` — `CombatRoutineHostAbilitiesFacade`：五个纯值门面，`IClock` 必填，`Log` 按包限流 20 条/秒，Dispose 后抛 `ObjectDisposedException`。
- `Hotkeys/` — `CombatRoutineHotkeys`（`[Service]`，不是 `IFrameworkUpdate`）、`HotkeyCapture`。
- `Timing/` — `CombatRoutineClockProvider`：把 **`IComputeClock`** 的微秒读数暴露成 ACR 的 `ICombatRoutineClock`。它服务的是**规划器的搜索预算**（"这一帧还能搜多久"），不是调度链时间轴——第 2 条约定不因它松动。**必须是 `IComputeClock` 而不是 `IClock`**：模拟器把 `IClock` 整体换成只随 `world.Advance()` 前进的虚拟时钟，一次搜索内部的读数会恒定 ⇒ `PlanDeadline` 永不到期 ⇒ `stop=Exhausted` 与"问题很小"同形（第 84 轮实测把 `--ai-run` 从 13.3s 拖到 20.4s 而决策读数逐位不变）。`ClockPrecisionTests` 用反射钉住构造参数类型，因为运行期读数区分不出来。

## 约定

1. 只有一个每帧驱动入口：新逻辑挂进 `CombatRoutineFrameCoordinator`，不挂第二个 `IFrameworkUpdate`；唯一例外是 `RotationOverlayRenderer`（优先级 7）。
2. 调度链的时间只来自帧；帧外的 stop / reload / 换 scope 用 `CombatScheduler._lastFrameMs`，不注入 `IClock`、不取 `Environment.TickCount64`。
3. 暂停/停止不停摆：前面的 `ObserveScope`…`LastFrame` 都先发生，`RunLifecycle` 却更早返回——暂停时 `OnUpdate` 不被调。执行门四输入：`IsEnabled`、`IsDead`、`IsBetweenAreas`、`_auras.IsPlayerOccupied()`。
4. 热重载在框架线程上同步等待：裸 `await Task` 是编译错误；ImGui 按钮回调里不继续用本帧早先取到的快照（ALC 卸载后失效）。
5. `ExpectedKind` 必须覆盖 `UiControlKind` 的全部值，`DrawOne` 的 switch 同步补分支，否则控件静默不画。
6. 热键：`Observe` 在 `IsRecording` 判断之前；录制期间照调 `EvaluateHotkeys` 但回调换 `static _ => false`；修饰键整族不算主键；`Esc` 先判；冲突只提示不拦人；`reloadRequested` 后当帧 `return`；`IsFocused` 恒真。

## Rotation：包生命周期

- 加载整目录全有或全无：任何一步失败走同一条清理路径返回 null，映射 `InvalidDefinition`。
- 重载 break-before-make：先关旧会话（拒新回调 → drain → 投递 `Exit` → 释放 package root → `ALC.Unload`）再读新 DLL；反了会抹掉新包同名资源。
- session 先注册进 `PackageInvocationRegistry` 再碰 package 代码；释放闭包里 `context.Unload()` 一定执行，不放进 try 末尾。
- `_sessions` / `_records` 只整体换（`Interlocked.Exchange` + `Volatile`）；就地增删会让 `Snapshot` 抛 `InvalidOperationException`。
- 补投走 `OnExitForFailedSelection()`：普通 `OnExit` 被 faulted 短路吃掉；不合并成 `OnExit(bool)`（默认值参数会绕开只重写无参的那份）。
- 加载期只校验 package id（没有 ABI 版本号、没有版本门禁）；重载入口只有三个：ImGui 按钮、首帧、切职。`AcrRootDirectory` 按布局算：开发布局（`Output/<配置>/AEAssist4`）取父目录 + `ACR`，真机布局（`...\plugin\AEAssist4`）取上两级 + `ACR`。

## Timeline：外部 JSON 时间轴

- 数据在宿主配置目录的 `Timelines/{territoryId}/*.json`（回退 `Timelines/default/`），不在 ACR 包里；`acrId` 选 rotation，ACR 只注册 mutation/command/hotkey/事实/变量；树是阻塞式的，不提交动作。
- 引用校验在加载期：mutationKey、command、hotkeyKey、变量名、fact 名、catalog 键必须命中名单，否则整份拒；容量超限整次拒，不扩容、不截断。
- 三值纪律：缺数据一律 `Unknown`；空集合不是缺失（`PartyCount` / `HostileCount` / `EntityExists` 按 0）；来源没报告分区则整帧不发布。
- `Publish` 是缓存重置点，也是唯一结构校验点：编译全树 → 校验规模、形状、变量必须声明过 → 通过才覆盖，失败保留上一份。每帧顺序固定：`SetPaused` → 按需 `Publish` → `Tick` → `DrainDispatched`。
- 节点是纯值、状态是数组：DFS 前序扁平数组，子节点不连续，下标经 `_childIndices` 查。阻塞叶：`wait` 按帧、`delay` 按轮，只有有限循环翻轮才复位 `_firedFrame`（`delay(0)` 的 `times: 3` 可在同一帧派发三次）；`times: 0` 不清该标记。
- 命名事实是上一帧的值；`ResetRun` 是唯一换 generation 点。时间轴由 `CombatRoutineService` 挑：场景 → `acrId` → 本会话临时选择（不落盘）。

## Targeting：帧发布

- `TryPublish` 分段固定：换缓冲 → 窗口起止 → 记两个 generation → 帧头 → 记忆校验 → 事件（并立刻推进窗口）→ 玩家 → 实体/小队/状态 → 动作状态 → 量谱 → 默认值 → 复查 generation → 索引 → `OnPublished`。
- 跳帧是整帧的事、回调不执行（玩家非法、拷贝失败、溢出、动作采样失败、generation 变）；事件窗口无条件推进；量谱结构非法只丢分区。事件批永不导致跳帧（翻成 `CombatEventBatch.Loss`）。`OnPublished` 在 callback 之后，callback 抛异常则下帧重发。
- 切片只在当前 callback 内有效（两台缓冲隔一帧复用）；`ConfigureActions` 按 key 稳定排序，排序即槽位顺序，超容量直接抛。
- 目标记忆只认用户观测（`Origin == User`、ObjectId 非零、类别可识别）；territory/session 变则三槽全清。`Resolve` 只查当前帧、不改记忆，错误码只用 `TargetMissing` / `TargetUnavailable` / `InvalidTarget`。
- `RunFrame` 在时间轴和调度器之前调用独立的 `ICombatFrameTargetSelector`；活动 ACR 可经 `IAoeTargetingProvider` 提供只读群攻建议（启用、未暂停或停止、无活动序列时），回调经包 registry 管理。建议单独写入 `CombatFrame.AoeTargeting`，供 resolver 绑定技能键和目标；成功提交给非硬目标时经 MemApi 短暂描边。通用排序的硬目标切换确认后更新本帧的两个硬目标字段，并通过 `OnProgrammaticTargetSelected` 同步来源的观察基线。
- `Targeting/Selection/` 是"这个目标能不能打"的默认法则：`TargetSelection`（法则本体在 Contracts，包与宿主共用同一份）、`HostileTargetAdmission`（把一次意图折成待检 ObjectId，非敌对意图直接放行）、`TargetRejectionMemory`（视线 562 的短窗口记忆，只记 562 不记 566）。
- 强制点在 `IActionExecutionHost.Freeze`：倒计时只许当前选中目标（不要求敌对分类，队友除外），其余时间只许敌对列表成员或当前目标；只否同一个 ObjectId，绝不重选替代。
- 不直接调 Dalamud / FFXIVClientStructs。`default(ResolvedActionTarget)` 的 `Kind` 与 `ObjectId` 都是 0；`default(TargetResolution)` 是"失败但 ErrorCode 为 None"，判成败用 `Succeeded`；`TryReadLiveEntity` 默认只扫 256 个实体。

## Ui：作者声明的宿主实现

- `RotationUiService.cs` / `RotationUiStore.cs` / `RotationUiSchema.cs` 是同一个类型的三个 `partial`；`Session` 是 `private` 嵌套 `partial`，加会话成员走 `IRotationUiSession`。
- 渲染器不直接写会话：值类走 `SetSetting` / `SetControl`，按钮类走 `IBindingDispatcher.Dispatch`，两条路都校验并落盘排队。
- `Freeze` 是每个新字段的抄写网（`UiControl.DescriptionKey` / `SectionKey`、`RotationUi.Presets` / `Panes`、`RotationHotkey.IconFile` / `IconId` / `IconActionId`），漏一行就"界面永远看不到它"。
- 图标解析只有一份：`Ui/HotkeyIconResolver`（`IconFile` → `IconId` → `IconActionId` → 绑定反查的 `CanonicalId`），面板热键页与浮层热键窗格都走它；格子外观只有一份：`Framework/Windows/HotkeyIconSkin`。
- 图标声明与动作 id 可以按会话缓存；`IMemApiIcon` 借出的 wrap 与句柄只在当前绘制帧有效，图标、边框与充能贴图都必须在使用前重新获取，取不到时下一帧继续尝试。
- 说明性文字只走 tooltip，不常驻：`UiTooltip.ForLast`。键位角标走 `HotkeyFormatter.Format`（缩写 `C`/`S`/`A`），tooltip 里写全称走 `Describe`。

## 验证

```powershell
dotnet build src/AEAssist4
dotnet test test/AEAssist4.CombatRoutine.Tests
```
