# AEAssist4 — 插件核心业务库（Core）

Core 不实现 `IDalamudPlugin`。Loader 与 Core 的契约面只有 `IDalamudHost` 与 `CoreEntry.Initialize`（Loader 反射路径无参 / 带 `runtimeRoot` 双重载，另有一个 Simulator `IServiceCollection` + `overrides` 重载）；Loader 不引用 Core，反射入口签名仅含 Dalamud/BCL 类型。

## 本目录顶层类型

- `App` — 全局静态门面：`Resolve<T>()` / `GetServices<T>()` / `Loc()`，缓存 `IServiceProvider`、`BaseDirectory`、`CoreDirectory`、`ResourcesDirectory`、`LogDirectory`，持有 Core 唯一的 `IFramework.Update` 订阅点。
- `CoreEntry` — `Initialize` 保留 Loader 旧签名，新签名在 `runtimeRoot` 后接收 `releaseVersion`，模拟器仍走 `IServiceCollection` + `overrides`；由 `RuntimePathLayout` 以 Loader 所在目录为基准统一解析运行目录、静态资源、ACR 根、`TimelineSkills`、`Timelines` 与日志目录（开发布局日志落 `Output/<Cfg>/Log/<Role>`，生产布局统一落 `{RuntimeRoot}/Log`，时间轴与外部 ACR 目录均落在 Loader 同级，并保留旧 `{pluginConfigDir}/Timelines` 只读兼容），装配模块、Debug RPC、窗口与浮层，挂接 `App.Shutdown`，启动时打开 `MainWindow`。
- `IDalamudHost` — 宿主服务袋（含 `IGameInteropProvider`、`IDutyState` 等）。
- `DalamudServiceHost` — `IDalamudHost` 实现；`UiBuilder` 由 `IDalamudPluginInterface` 派生，构造参数比 `IDalamudHost` 属性少 1 个，数量与顺序与 Loader 的 `EntrySignature` 逐位一致。
- `AssemblyInfo.cs` — 仅声明 `InternalsVisibleTo`（`AEAssist4.CombatRoutine.Tests`、`AEAssist4.CombatRoutine.Benchmarks`、`AEAssist4.Simulator`），无顶层类型。

加宿主服务须同步改 `IDalamudHost`、`DalamudServiceHost`、`CoreEntry` 的 Loader 重载及 `AEAssist4.Loader` 转发链。

## 直属子目录

- `Config/` — 配置模型、集中常量（`UpdatePriorities` / `ModuleOrder` / `ResourcePaths`）与 i18n 资源 `loc/{lang}.json`。
- `Framework/` — 机制层 `AEAssist4.Framework.*`：DI、MemApi、生命周期、窗口、日志、i18n、在线数据、诊断。见 `Framework/AGENTS.md` 与 `Framework/MemApi/AGENTS.md`。
- `Modules/` — 业务模块（目录名不入命名空间）：
  - `Home/` — `HomeModule` 显示战斗状态、快捷操作和系统健康。
  - `CombatRoutine/` — ACR 宿主编排、调度、热键、时间轴与浮层，见 `Modules/CombatRoutine/AGENTS.md`。
  - `Actions/` — 框架共通技能（`ActionsModule`、`FrameworkActionDecision` / `FrameworkInterruptDecision` / `FrameworkRaiseDecision`）：统一自动盾姿（优先取 `JobCatalog` 的 `IJobClient.TankStance`，取不到时回退基础职业盾姿表）、内丹、醒梦、速行、防击退（接入 BMR 预测）、打断、复活。
  - `Automation/` — 新月岛辅助职业副本技能自动配置页。
  - `TargetSelector/` — 默认按场景自动选敌（副本固定 / FATE / 狩猎 / 深层迷宫 / 野外与住宅区木桩）、通用排序与多套副本规则（`WindurstAlexander` / `MesoTerminal` / `MandragoraCrew` / `PilgrimsTraverse` / `TitanHardTargetRule`），见 `docs/target-selector.md`。
  - `OnlineData/` — 在线数据中心页面（同步状态、来源与 AoE 名单检索）。
- `Branding/AE2Logo.png` — 内嵌到 Core，主窗口与模拟器共用。热键皮肤优先使用游戏图集，否则用 ImGui 绘制，不分发 `Resources/`。

## 组合与注册

- 组合根为 `Framework/Di/ServiceRegistrar`；`[Service]` 与 `[Module]` 注册由源生成器产出，不手写 `AddSingleton`。
- ME.DI 仅在 Core 内部使用；优先构造注入，仅 ImGui 热路径使用 `App.Resolve<T>()` / `App.Loc()`。
- `Configuration` 走工厂注册（`GetPluginConfig() as Configuration ?? new Configuration()`），不可改为 `[Service]`（反序列化要求无参构造且须从宿主读取）。
- 容器单例在 `App.Shutdown` 时按注册逆序释放，服务须无状态或幂等实现 `IDisposable`。

## 每帧管线

- 实现 `IFrameworkUpdate`，`Priority` 取 `Config/UpdatePriorities.cs`：0 `SyncContextDrain`（`FrameworkDispatcher`）、1 `Timer`（`TimerManager`）、3 `MemApiActionTracking`（`MemApiAction`，模拟环境经 `IFrameworkUpdateSuppression` 排除）、5 `CombatRoutine`（`CombatRoutineFrameCoordinator`）、6 `ModuleUpdate`（`ModuleManager`）、7 `OverlayLayoutFlush`（`RotationOverlayRenderer`）、8 `DtrBar`（`CombatDtrBar`）。2 与 4 保留为空槽，新服务追加到 8 之后。
- `App.Initialize` 按 `Priority` 升序缓存并逐项 try/catch 派发，单个服务异常不中断同帧其余服务。
- 除 `App` 外订阅 `IFramework.Update` 触发 `AEAS0003`；漏标 `[Service]` 的 `IFrameworkUpdate` 不会进入管线（无编译告警），排查"Update 不执行"先核对 `IEnumerable<IFrameworkUpdate>`。

## 窗口与浮层

- `Window` 子类须落在 `Framework/Windows/`、`internal sealed`、标 `[Service]`（`AEAS0005`），标题使用 `###` 固定 ImGui ID。
- 窗口注册集中在 `CoreEntry` 私有构造函数：`IWindowHost.Add(MainWindow)`、`Add(MainWindowDock)`（宿主设置 `ConfigWindow` 已是主窗口里的一页，经 `MainWindow.ToggleSettings` 切换，不再单独注册），并将 `IWindowHost.Draw` 与全部 `IEnumerable<IUiOverlayRenderer>`（由 `Modules/CombatRoutine/Ui/RotationOverlayRenderer` 等模块提供）统一订阅到 `IUiBuilder.Draw`。
- 战斗浮层为运行期动态窗格，通过 `IUiOverlayRenderer` 解耦，不是 `Window` 子类。

## 配置

- `Configuration`（命名空间 `AEAssist4.Config`，避免 CS0118）包含 `Version`、`UiLanguage`、`CombatRoutine`、`TargetSelector`、`DutyActions`、`RecordEnemyAoes`、`DebugRpc`、`Probe`，经 `IPluginConfiguration` 持久化。
- `UiLanguage` 为界面语言的显式覆盖（空串 = 跟随游戏客户端语言，`zh-CN` / `en` 为具体选择），只影响插件文案、不改游戏语言；设置窗口改完立即 `ILocalization.Reload()` 并落盘。
- ACR 宿主设置归 `CombatRoutineSettings`；`PotionStat` 枚举值对应 `ItemFood.Params[0].BaseParam.RowId`，`PotionChoices` 为 0 或缺失代表未选择。
- `DebugRpcSettings.Enabled` 默认 false、`Port` 默认 27183；`ProbeSettings` 默认关闭（排障才开），`SampleIntervalMs = 1000`、`IncludeStatuses = true`。
- `Config/UpdatePriorities.cs` 与 `Config/ModuleOrder.cs` 集中维护编号与模块展示顺序。

## i18n 与线程

- 点分键 `App.Loc("key")` 查嵌入资源 `AEAssist4.Config.loc.{lang}.json`：`zh*` → `zh-cn.json`，其余 `{lang}.json`，缺失回退 `en.json`，再缺返回 key；调用点后附中文注释，字面量禁含中文（`AEAS0001`）。
- 框架线程无 ambient `SynchronizationContext`，CA2007 在本工程为 Error；公共异步出口返回 `ContextFreeTask`，切回框架线程走 `FrameworkDispatcher.Post` 或 `await dispatcher.SwitchToFrameworkThread()`。ACR 热重载在框架线程同步等待，漏 `ConfigureAwait(false)` 会导致死锁。

## 验证

```powershell
dotnet build src/AEAssist4 -c Debug -p:Platform=x64
```
