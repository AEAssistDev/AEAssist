# CombatRoutine — ACR 的宿主编排

命名空间 `AEAssist4.CombatRoutine`；动作出口 `CombatScheduler.Submit`，每帧主入口 `CombatRoutineFrameCoordinator`（优先级 5）。

## 本目录顶层类型

- `CombatRoutineModule` — 顶层三态控制条（`SegmentedStateBar`）与浮窗快捷发射器 + 单层 3 页签 `SegmentedTabs`（概览与时间轴 / ACR 仓库 / 开发者）；`Update()` 为空实现（非 `IFrameworkUpdate`），热键录制超时改由 `RotationOverlayRenderer` 驱动。
- `RotationPanel` — 拆为 3 个 `partial` 文件：`RotationPanel.cs`（顶部状态卡片、三大独立浮窗 + 独立工具面板快捷发射器、概览与时间轴页签及宿主执行策略）、`RotationPanel.Repositories.cs`（外部 ACR 仓库配置/探查/按需下载/卸载界面）、`RotationPanel.Developer.cs`（开发者面加载清单/热重载/诊断树）。原 `RotationPanel.Overlay.cs` 已移除，浮层与面板管理收敛至 `AcrHubWindow`。
- `AcrComponentRenderer` — `internal static` 声明式控件渲染器（`DrawComponents` / `DrawOne`）。
- `HotkeyFormatter` — `internal static` 键位格式化（`Format` 缩写 `C`/`S`/`A`、`Describe` 全称 `Ctrl`/`Shift`/`Alt`、`KeyName`）。

## 直属子目录

- `Scheduling/` — 帧调度、plan 状态机、lane、提交门、手操插队、自动减伤与 attempt ledger，见 `Scheduling/AGENTS.md`。
- `Rotation/` — ACR 包发现、可回收 ALC 加载、ABI 版本握手、回调门控与热重载/单包卸载（`RotationManager`、`PackageAssemblyLoadContext`、`PackageInvocationRegistry`、`PackageRotationProxy`、`RotationFactStore`）。
- `Repository/` — 外部 ACR 仓库探查与按需下载（`AcrRepositoryService`、`AcrRepositoryUrlResolver`、`AcrRepositoryManifest`、`AcrPackageInstaller`、`AcrRepositoryModels`），支持 GitHub/Gitee `acr-repo.json` v1、Release 资产优先与 zip/散文件回退、SHA-256 校验与安全暂存替换。
- `Timeline/` — 外部 JSON 时间轴加载、校验与解释（`CombatTimelineService`、`CombatTimelineProvider`、`EncounterTimelineLoader`、`TimelineInterpreter`）。
- `Targeting/` — 帧采样发布（`CombatFramePublisher`）、目标记忆/解析与 `Selection/` 敌对准入及拒绝记忆。
- `Ui/` — 作者声明式 UI 会话/持久化、绑定派发、框架战斗开关与浮窗渲染器（`RotationOverlayRenderer`、`AcrHubWindow`、`AcrPanelContext`、`RotationUiService`、`BindingDispatcher`、`HotkeyIconResolver`、`FrameworkCombatToggle`）。
- `Diagnostics/` — `CombatRoutineDebugStateProvider`（`verdicts`）、`PlayerStatsDebugStateProvider`（`stats`）、`ActionPotencyDebugStateProvider`（`actions`）、`WorldProbe` / `WorldProbeLines`（`WORLD` 诊断行）。
- `Hosting/` — `CombatRoutineHostAbilitiesFacade`（五个纯值能力门面，`IClock` 必填，`Log` 限流 20 条/秒，Dispose 后抛 `ObjectDisposedException`）。
- `Hotkeys/` — `CombatRoutineHotkeys`（`[Service]`，非 `IFrameworkUpdate`）、`HotkeyCapture`、`ICombatHotkeyInput`、`DalamudKeyStateHotkeyInput`。
- `Timing/` — `CombatRoutineClockProvider`：将 `IComputeClock` 微秒读数包装为 `ICombatRoutineClock` 供规划搜索预算使用（不可用 `IClock`，由 `ClockPrecisionTests` 锁定）。

## 局部约定

1. 每帧决策入口只有 `CombatRoutineFrameCoordinator`（优先级 5）；本模块唯一的另一个 `IFrameworkUpdate` 是 `Ui/RotationOverlayRenderer`（优先级 7，仅做布局节流落盘，不参与决策）。
2. 调度链时间只来自帧；帧外 stop / reload / 换 scope 使用 `CombatScheduler._lastFrameMs`，不用 `IClock` 或 `TickCount64`。
3. 执行门位于 `ObserveScope`…`LastFrame` 与 `RunLifecycle` 之后；任一门条件（`IsEnabled`、`IsDead`、`IsBetweenAreas`、`_auras.IsPlayerOccupied()`）不满足即返回且不调用 `OnUpdate`。
4. 热重载在框架线程同步等待（受 CA2007 约束）；ImGui 回调不得复用跨 ALC 卸载的本帧快照。
5. `ExpectedKind` 须覆盖 `UiControlKind` 全值且与 `DrawOne` 的 `switch` 同步，否则控件静默不画。
6. 热键：`Observe` 先于 `IsRecording`；录制期仍调 `EvaluateHotkeys` 但回调为 `static _ => false`；修饰键不算主键、`Esc` 优先处理、`reloadRequested` 后当帧直接 `return`。

## Rotation：包生命周期与 ABI 握手

- 整目录全有或全无：任一步失败走统一清理路径返回 null。加载期校验程序集级 `CombatRoutinePackageAttribute` 的 package id 与 `ContractVersion` 落在 `[CombatRoutineContractVersion.MinSupported, Current]` 范围内，不兼容记 `IncompatibleContractVersion`（`RotationManager.TryCreateCandidate`）。
- 重载遵循 break-before-make：先停旧会话（拒新回调 → drain → 投递 `Exit` → 释放 package root → `ALC.Unload`）再装载新 DLL，同时按目录联动刷新职业包 `JobPackCatalog`。
- session 先入 `PackageInvocationRegistry` 再执行包代码；释放路径确保 `context.Unload()` 执行。`_sessions` / `_records` 仅整体原子替换（`Interlocked.Exchange` + `Volatile`）。
- 选中失败的补投退出走 `OnExitForFailedSelection()`，不合并成带默认参数的 `OnExit(bool)`。
- `AcrRootDirectory`：由 `RuntimePathLayout.ResolveAcrRootDirectory` 解析——优先取运行时根下 `ACR`，其次开发布局（`Output/<Config>/*`）取父目录 + `ACR`，仅当旧布局上两级已存在 `ACR` 时回退。

## Timeline：外部 JSON 时间轴

- 位于 Loader 运行时同级目录 `Timelines/{territoryId}/*.json`（兼容旧式 `{pluginConfigDir}/Timelines`、回退 `Timelines/default/`），ACR 仅注册 mutation / command / hotkey / fact / 变量；触发器树只派发不直接提交动作。用户可在界面一键打开同级 `TimelineSkills/` 中的 Studio 编辑器直接精修当前目录。
- 加载期经共享校验器校验 schema v3 及所有引用键与容量上限，越界整份拒绝不截断。三值逻辑：缺数据一律 `Unknown`，空集合按 0 处理。
- `Publish` 为缓存重置与唯一编译校验点，校验失败保留上一份快照；每帧顺序 `SetPaused` → 按需 `Publish` → `Tick` → `DrainDispatched`。DFS 前序扁平数组存储节点状态，`ResetRun` 为唯一换 generation 入口。

## Targeting：帧发布与准入

- `TryPublish` 分段固定：换双缓冲 → 事件窗口 → generation → 帧头 → 目标记忆 → 事件 → 玩家 → 实体/小队/状态 → 动作 → 量谱 → 默认值 → 复查 generation → 索引 → `OnPublished`。
- 跳帧整帧不触发回调（玩家非法、拷贝失败、溢出、采样失败、generation 变更）；事件窗口无条件推进，事件批异常转为 `CombatEventBatch.Loss`；量谱非法仅丢量谱分区。双缓冲切片仅当帧回调内有效；`ConfigureActions` 按 key 稳定排序即槽位顺序。
- `RunFrame` 先于时间轴与调度器执行 `ICombatFrameTargetSelector`；活动 ACR 经 `IAoeTargetingProvider` 输出只读 AoE 建议写入 `CombatFrame.AoeTargeting`，非硬目标提交时经 `IMemApiTargetOutline` 短暂描边，硬目标切换后同步 `OnProgrammaticTargetSelected`。
- `Targeting/Selection/`：`TargetSelection`（定义在 Contracts）、`HostileTargetAdmission`、`TargetRejectionMemory`（记录 562 短窗口，不记 566）。强制点在 `IActionExecutionHost.Freeze`，只拒绝指定 `ObjectId`、不静默改选。

## Ui 与浮层渲染

- `RotationUiService` 拆为 3 个 `partial` 文件（`RotationUiService.cs` / `RotationUiStore.cs` / `RotationUiSchema.cs`），嵌套 `Session` 经 `IRotationUiSession` 暴露。值修改走 `SetSetting`/`SetControl`，按钮走 `IBindingDispatcher.Dispatch`，均校验后排队落盘。
- `RotationUiSchema.Freeze` 逐字段冻结作者声明（含 `DescriptionKey`/`SectionKey`/`Presets`/`Panes`/`Icon*`），新增字段须同步冻结。
- `RotationOverlayRenderer`（`Ui/RotationOverlayRenderer.cs`）注册为 `[Service(typeof(IUiOverlayRenderer))]` 并实现 `IFrameworkUpdate`（优先级 7，`LayoutFlushThrottleMs = 500`）：统一绘制三大独立浮窗（Popup 1 快捷键浮层 / Popup 2 无圆点胶囊开关浮层 / Popup 3 `AcrHubWindow` 总览窗）与已弹出的 `IAcrStandalonePanel` 独立工具窗口；`OnFrameworkUpdate` 仅执行 `AcrHubWindow.TickHotkeyRecording()` 与布局节流落盘，绝不在 `Draw()` 做磁盘 IO。
- `AcrHubWindow`（`Ui/AcrHubWindow.cs`）提供左导航右内容布局（`NavRailLayout`），统一承载更新日志、循环设置、自定义面板（含热键录制与冲突提示）、自定义样式（含实时迷你预览）、内嵌 `IAcrStandalonePanel`（支持一键弹出/收回）与遗留自定义页签。
- 图标解析收敛在 `Ui/HotkeyIconResolver`（`IconFile` → `IconId` → `IconActionId` → 绑定反查 `CanonicalId`），格子外观复用 `Framework/Windows/HotkeyIconSkin`；`IMemApiIcon` 句柄仅当绘制帧有效，每帧重取。

## 验证

```powershell
dotnet build src/AEAssist4 -c Debug -p:Platform=x64
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64
```
