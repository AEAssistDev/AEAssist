# CombatRoutine — ACR 的宿主编排

命名空间 `AEAssist4.CombatRoutine`；动作出口 `CombatScheduler.Submit`，每帧主入口 `CombatRoutineFrameCoordinator`（优先级 5）。

## 本目录顶层类型

- `CombatRoutineModule` — 顶层三态控制条（`SegmentedStateBar`）与浮窗快捷发射器 + 单层 3 页签 `SegmentedTabs`（概览与时间轴 / ACR 仓库 / 开发者）；`Update()` 为空实现（非 `IFrameworkUpdate`），热键录制超时由 `RotationOverlayRenderer` 驱动。
- `RotationPanel` — 3 个 `partial` 文件：`RotationPanel.cs`（状态卡片、浮窗发射器、概览/时间轴与执行策略）、`RotationPanel.Repositories.cs`（外部 ACR 仓库界面）、`RotationPanel.Developer.cs`（加载清单、热重载与诊断树）。
- `AcrComponentRenderer` — `internal static` 声明式控件渲染器（`DrawComponentsInCards` / `DrawWidgetOnly` / `DrawOne`）。
- `HotkeyFormatter` — `internal static` 键位格式化（`Format` 缩写 `C`/`S`/`A`、`Describe` 全称 `Ctrl`/`Shift`/`Alt`、`KeyName`）。

## 直属子目录

- `Scheduling/` — 帧调度、plan 状态机、lane、提交门、手操插队、自动减伤与 attempt ledger，见 `Scheduling/AGENTS.md`。
- `Rotation/` — ACR 包发现、可回收 ALC 加载、ABI 握手、回调门控与热重载/单包卸载（`RotationManager`、`PackageAssemblyLoadContext`、`PackageInvocationRegistry`、`PackageRotationProxy`、`RotationFactStore`）。
- `Repository/` — 外部 ACR 仓库探查与安装（`AcrRepositoryService`、`AcrRepositoryUrlResolver`、`AcrRepositoryManifest`、`AcrPackageInstaller`、`AcrRepositoryModels`）；规范见 `docs/contracts/external-acr-repo-v1.md`。
- `Timeline/` — 外部 JSON 时间轴加载、校验、C# 脚本宿主与解释（`CombatTimelineService`、`CombatTimelineProvider`、`EncounterTimelineLoader`、`TimelineInterpreter`、`TimelineJobLowering`、`TimelineScriptHost`）。
- `Targeting/` — 帧采样发布（`CombatFramePublisher`、`ReadOnlyArrayMemoryManager`）、目标记忆/解析与 `Selection/` 敌对准入及拒绝记忆。
- `Ui/` — 作者 UI 会话与浮窗渲染（`RotationOverlayRenderer`、`AcrHubWindow`、`AcrPanelContext`、`RotationUiService`、`BindingDispatcher`、`HotkeyIconResolver`、`FrameworkCombatToggle`）。
- `Diagnostics/` — `CombatRoutineDebugStateProvider`（`verdicts`）、`PlayerStatsDebugStateProvider`（`stats`）、`ActionPotencyDebugStateProvider`（`actions`）、`WorldProbe` / `WorldProbeLines`（`WORLD` 诊断行）。
- `Hosting/` — `CombatRoutineHostAbilitiesFacade`（五个纯值能力门面，`IClock` 必填，`Log` 限流 20 条/秒，Dispose 后抛 `ObjectDisposedException`）。
- `Hotkeys/` — `CombatRoutineHotkeys`（`[Service]`，非 `IFrameworkUpdate`）、`HotkeyCapture`、`ICombatHotkeyInput`、`DalamudKeyStateHotkeyInput`。
- `Timing/` — `CombatRoutineClockProvider`：将 `IComputeClock` 微秒读数包装为 `ICombatRoutineClock` 供规划搜索预算使用（不可用 `IClock`，由 `ClockPrecisionTests` 锁定）。

## 局部约定

1. 每帧决策入口只有 `CombatRoutineFrameCoordinator`（优先级 5）。`Ui/RotationOverlayRenderer`（优先级 7，布局节流落盘）和 `Ui/CombatDtrBar`（优先级 8，刷新服务器信息栏）不参与决策。
2. 调度链时间只来自帧；帧外 stop / reload / 换 scope 使用 `CombatScheduler._lastFrameMs`，不用 `IClock` 或 `TickCount64`。
3. 执行门位于 `ObserveScope`…`LastFrame` 与 `RunLifecycle` 之后；任一门条件（`IsEnabled`、`IsDead`、`IsBetweenAreas`、`_auras.IsPlayerOccupied()`）不满足即返回且不调用 `OnUpdate`。
4. 热重载在框架线程同步等待（受 CA2007 约束）；ImGui 回调不得复用跨 ALC 卸载的本帧快照。
5. `ExpectedKind` 须覆盖 `UiControlKind` 全值且与 `DrawOne` 的 `switch` 同步，否则控件静默不画。
6. 热键：`Observe` 先于 `IsRecording`；录制期仍调 `EvaluateHotkeys` 但回调为 `static _ => false`；修饰键不算主键、`Esc` 优先处理、`reloadRequested` 后当帧直接 `return`。

## Rotation：包生命周期与 ABI 握手

- 整目录全有或全无：任一步失败走统一清理路径返回 null；校验程序集 `CombatRoutinePackageAttribute` 的 package id 与 `ContractVersion` ∈ `[MinSupported, Current]`，不兼容记 `IncompatibleContractVersion`（`RotationManager.TryCreateCandidate`）。
- 重载遵循 break-before-make：先停旧会话（拒新回调 → drain → `Exit` → 释放 root → `ALC.Unload`）再装新 DLL；`AcrRootDirectory` 由 `RuntimePathLayout.ResolveAcrRootDirectory` 解析。
- session 先入 `PackageInvocationRegistry` 再执行包代码；释放路径确保 `context.Unload()`；`_sessions`/`_records` 仅以 `Interlocked.Exchange` + `Volatile` 原子替换；选中失败补投退出走 `OnExitForFailedSelection()`。

## Timeline：外部 JSON 时间轴

- 目录由 `RuntimePathLayout.ResolveTimelinesDirectory` 解析（主路径 `{RuntimeRoot}/Timelines`，回退 `Output/<Cfg>/Timelines` 与旧 `{pluginConfigDir}/Timelines`），ACR 仅注册 mutation/command/hotkey/fact/变量；触发器树只派发不直接提交动作。
- 加载期经共享 `TimelineDocumentValidator` 校验 schema v4、引用键、C# 脚本沙箱与容量上限，越界整份拒绝不截断；三值逻辑缺数据为 `Unknown`、空集合按 0 处理。
- `Publish` 为缓存重置与唯一编译校验点，失败保留上一份快照；每帧顺序 `SetPaused` → 按需 `Publish` → `Tick` → `DrainDispatched`。DFS 前序扁平数组存储节点状态，`ResetRun` 为唯一换 generation 入口。

## Targeting：帧发布与准入

- `TryPublish` 分段固定：换双缓冲 → 事件窗口 → generation → 帧头 → 目标记忆 → 事件 → 玩家 → 实体/小队/状态 → 动作 → 量谱 → 默认值 → 复查 generation → 索引 → `OnPublished`。
- 跳帧整帧不触发回调（玩家非法/拷贝失败/溢出/采样失败/generation 变更）；事件窗口无条件推进，事件批异常转为 `CombatEventBatch.Loss`；量谱非法仅丢量谱分区；双缓冲切片仅当帧回调有效，`ConfigureActions` 按 key 稳定排序。
- `RunFrame` 先于时间轴与调度器执行 `ICombatFrameTargetSelector`；活动 ACR 经 `IAoeTargetingProvider` 写入 `CombatFrame.AoeTargeting`，非硬目标提交时经 `IMemApiTargetOutline` 短暂描边，硬目标切换后同步 `OnProgrammaticTargetSelected`。
- `Targeting/Selection/`：`TargetSelection`（Contracts）、`HostileTargetAdmission`、`TargetRejectionMemory`（记 562、不记 566）；强制点在 `IActionExecutionHost.Freeze`，仅拒指定 `ObjectId`、不静默改选。

## Ui 与浮层渲染

- `RotationUiService`（`RotationUiService.cs` / `RotationUiStore.cs` / `RotationUiSchema.cs`）经 `IRotationUiSession` 暴露会话；`SetSetting`/`SetControl` 改值，按钮走 `IBindingDispatcher.Dispatch` 并在校验后排队落盘；`RotationUiSchema.Freeze` 须同步冻结全部扩展字段。
- `RotationOverlayRenderer`（`[Service(typeof(IUiOverlayRenderer))]`，`IFrameworkUpdate` 优先级 7，`LayoutFlushThrottleMs = 500`）绘制三大浮窗与弹出式 `IAcrStandalonePanel`；`OnFrameworkUpdate` 仅驱动 `AcrHubWindow.TickHotkeyRecording()` 与布局节流落盘，`Draw()` 不做磁盘 IO。
- `AcrHubWindow`（`NavRailLayout`）承载更新日志、设置、面板/热键录制、样式预览与可弹出 `IAcrStandalonePanel`；图标经 `HotkeyIconResolver`（复用 `HotkeyIconSkin`）解析，`IMemApiIcon` 句柄每帧重取。

## 验证

```powershell
dotnet build src/AEAssist4 -c Debug -p:Platform=x64
dotnet build test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Debug/AEAssist4.CombatRoutine.Tests.dll -automated -noColor
```
