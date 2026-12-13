# Core / Framework — 机制层

命名空间 `AEAssist4.Framework.*`，只放框架机制。

## 本目录顶层类型

- `CoreVersionInfo`（`CoreVersionInfo.cs`）— 主窗口版本展示及实际运行版本号。
- `ReleaseNotes` / `ReleaseNote`（`ReleaseNotes.cs`）— 读取内嵌发布历史及旧版升级快照；`Windows/ReleaseNotesPage` 在主窗口展示后保存已读版本。
- `RuntimePathLayout`（`RuntimePathLayout.cs`）— `public sealed record RuntimePathLayout(RuntimeRoot, CoreDirectory, ResourcesDirectory, AcrRootDirectory, TimelineSkillsDirectory, TimelinesDirectory, LogDirectory)`；提供 `Resolve`、`ResolveTimelineSkillsDirectory`、`ResolveTimelinesDirectory`、`ResolveAcrRootDirectory`、`ResolveCoreAssemblyFilePath`，以 Loader 运行目录为锚点解析 `Core/`、`Resources/`、`ACR/`、`TimelineSkills/`、`Timelines/` 与 `Log/`（兼容 `Output/<Cfg>/` 开发布局与旧式 `{pluginConfigDir}/Timelines` / 上两级 `ACR`）。`CoreDirectory` 的规范落点始终是 `{RuntimeRoot}/Core`（缺失时也返回它，不回退根目录），旧 `AEAssist4/` 仅在真实存在时沿用；平铺布局靠 `ResolveCoreAssemblyFilePath` 的根目录探测兼容，规则须与 Loader 的 `RuntimeLayout` 逐条一致（`Loader/RuntimeLayoutParityTests` 锁定）。

## 直属子目录

- `Async/` — `ContextFreeTask` 与 awaiter。
- `Automation/` — 副本动作选择、提交复核及新月岛技能目录与触发条件。
- `Di/` — 组合根 `ServiceRegistrar` 与 `[Service]`。
- `Diagnostics/` — `IDebugStateProvider`、回环 HTTP `DebugRpcServer` 与 `runtime` section。
- `Extension/` — 游戏对象接口扩展方法（`IBattleCharaExtensions`）。
- `Lifecycle/` — `IFrameworkUpdate`、`IFrameworkUpdateSuppression`。
- `Localization/` — `ILocalization`、`LocalizationService`。
- `Log/` — `CoreLogger` 与五个限流门控（`LogChangeGate` / `LogKeyChangeGate` / `LogPeriodicGate` / `LogKeyPeriodicGate` / `LogOnceSet`）。
- `MemApi/` 与 `MemApiInterface/` — Dalamud 适配层与接口/DTO（共用命名空间 `AEAssist4.Framework.MemApi`），见 `MemApi/AGENTS.md`。
- `Modules/` — `IModule` / `IModuleStartup` / `ModuleManager` / `ModuleInfo`、`ICombatFrameTargetSelector`、`IAoeTargetingProvider`。
- `OnlineData/` — `OnlineDataCenter`（AoE、死刑、无敌、停手 ID 名单）、`OnlineJsonResource<T>`（后台刷新并缓存最后有效快照）、`EnemyAoeRecorder`（本地全队 AoE 采集）；仅随真实插件入口启动、随 Core 卸载停止。
- `Services/` — `Clock`（同时实现 `IClock` 与 `IComputeClock`）、`FrameworkDispatcher`、`TimerManager`、`AtomicJsonStore`、`PotionItemResolver`。
- `Windows/` — `MainWindow`、`MainWindowDock`（主界面关闭后的 AE2Logo 恢复图标）、`ConfigWindow`（宿主设置页，画在主窗口右侧，不是独立窗口）、`IWindowHost`、`DalamudWindowHost`、`IUiOverlayRenderer`、`HotkeyIconSkin`、`OverlayGrid`、`OverlayLayout*`、`OverlayItemKind`。

## Di

- `AddCore` 注册顺序固定：Dalamud 单服务 → `[Service]` 与 MemApi → 手工注册（如 `Clock` 同时映射到 `IClock` 与 `IComputeClock`）→ `Configuration` 工厂 → `[Module]`。
- 三个 `partial void` 钩子（`AddGeneratedDalamudServices` / `AddGeneratedServices` / `AddGeneratedModules`）由源生成器填充；扫不到目标时钩子保持为空且无编译告警。

## 每帧、时钟与单线程

- `App` 按 `IFrameworkUpdate.Priority` 升序缓存并逐项 try/catch 派发；`IFrameworkUpdateSuppression` 按具体实现类型排除指定每帧服务（线上不注册，模拟环境排除 `MemApiAction`）。
- 时间入口受 `AEAS0008`（Error）约束：帧内用 `frame.Header.SampledAtMs`，帧外用 `IClock`；`Clock` 是唯一白名单。搜索/规划预算须依赖 `IComputeClock`（不可用可被模拟器替换的 `IClock`，否则模拟世界内虚拟时钟在单帧搜索期静止导致预算永不过期）。
- `FrameworkDispatcher.Post` 永不内联，唯一排空点是其 `OnFrameworkUpdate`（优先级 0）；`SwitchToFrameworkThread()` 返回 `FrameworkThreadHandoff`，未 `MarkFrameworkThread` 时同步抛异常。
- `TimerManager` 为无锁单线程最小堆（`Wait(int)` 返回 `TimerDelay`），靠 `EnsureFrameworkThread` 守卫线程亲和性。
- 生产侧受 `AEAS0010`（禁线程/阻塞等待）与 `AEAS0011`（禁互斥原语）约束；后台 IO 接缝须在类型或方法上以 `[SuppressMessage]` 显式豁免（清单见 `src/AEAssist4.Analyzers/AGENTS.md`）。

## Async 与 Log

- 公共异步出口返回 `ContextFreeTask`（例外：`SwitchToFrameworkThread()` → `FrameworkThreadHandoff`、`TimerManager.Wait()` → `TimerDelay`）；方法体内部仍受 CA2007 约束，禁止通过 `AsTask()` 泄露裸 `Task`。
- `CoreLogger` 主日志 async sink 满时静默丢行，热路径先判断 `CoreLogger.IsDebugEnabled && gate.ShouldLog(...)` 再格式化；限流门控仅限框架线程使用、状态归实例字段，换 rotation / resume / restart 时 `Reset`。`Initialize(logDir)` 后 `SetMinimumLevel` 生效，退出须调用 `Shutdown()` 刷盘。

## Diagnostics

- `DebugRpcServer` 线程池接受连接，`SemaphoreSlim(4)` 限流（第 5 个返回 429，在读完请求后再获取槽位避免 RST）；数据投影经 `Post` + `WaitAsync(2000ms)` 在框架线程执行，超时回 503 `framework-thread-timeout`；`Project` 禁阻塞/IO/`await`。
- `Start()` 不向外抛异常，绑定失败仅写状态并记录 Error；端口取配置不做扫描。
- `DebugHttpProtocol.ReadRequest` 区分 `Incomplete` 与 `Malformed` 且不抛异常；单行 8 KB、头块 16 KB、body 64 KB，支持 `GET` / `POST` + `Content-Length`。
- 各 section 独立隔离故障：`Project` 返回 `false` 为 `NotPublished`，抛异常为 `ProviderFault`，超 `MaxSectionBytes` 整段标记不可用；重名先注册胜出并记 Warning。模块侧实现 `IDebugStateProvider` + `[Service(typeof(IDebugStateProvider))]` 接入，`DebugLogLevelController` 与 `CombatRoutine.VerboseLog` 双向同步。

## Localization、Modules、Windows 与 Extension

- `LocalizationService`（避开 `Localization` 同名引发 CS0118）：生效语言取 `Configuration.UiLanguage`，为空时跟随 Dalamud `UiLanguage`；`zh*` → `zh-cn.json`，其余 `{lang}.json`，缺省回退 `en.json`，再缺返回 key；语言切换投递到框架线程重建，坏 JSON 记 Warning 跳过。显式覆盖存在时忽略游戏语言变化回调，设置界面调 `Reload()` 立即重载。
- `[Module]` 标 `IModule` 注册为单例、标 `IModuleStartup` 由生成器调用 `ConfigureServices`。`ModuleManager`（优先级 6）须经 `Initialize` 按 `Info.Order` 排序并选中首项，逐模块 `Update()` 与聊天回调均 try/catch。
- `Window` 子类（`MainWindow` / `MainWindowDock`）受 `AEAS0005` 约束（位于 `Framework/Windows/`、`internal sealed`、`[Service]`），标题固定 `###` ID（`"AEAssist4##MainWindow"`、`"AEAssist4###MainWindowDock"`、`"AEAssist4 Settings###ConfigWindow"`）。`IWindowHost` 封装 `WindowSystem`（进程外 `WindowSystem.Draw()` 会阻塞，模拟环境替换之）。
- 动态浮层经 `IUiOverlayRenderer` 解耦（具体实现 `RotationOverlayRenderer` 在 `Modules/CombatRoutine/Ui/`）；`HotkeyIconSkin` 归本层供面板热键页与浮层共用，不反向依赖 `Modules`。
- `IBattleCharaExtensions` 允许首参为 null 并返回安全值：`IsBoss` / `IsDummy`（`NameId == 541`）统一转发至 `IMemApiCombat`，角色职能直接读快照的 `Role`。

## 验证

```powershell
dotnet build src/AEAssist4 -c Debug -p:Platform=x64
```
