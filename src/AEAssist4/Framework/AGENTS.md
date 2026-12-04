# Core / Framework — 机制层

命名空间 `AEAssist4.Framework.*`，只放机制。本目录没有直属 `.cs` 文件。

## 直属子目录

- `Async/` — `ContextFreeTask` 与 awaiter。
- `Automation/` — 副本动作选择和提交复核，以及新月岛的技能目录与触发条件。
- `Di/` — 组合根 `ServiceRegistrar` 与 `[Service]`。
- `Diagnostics/` — `IDebugStateProvider` + 回环 HTTP + `runtime` section。
- `Extension/` — 游戏对象接口上的纯扩展方法。
- `Lifecycle/` — `IFrameworkUpdate` / `IFrameworkUpdateSuppression`。
- `Localization/` — i18n 引擎 `ILocalization` / `LocalizationService`。
- `Log/` — `CoreLogger` 与五个限流门控。
- `MemApi/` — 适配器；`MemApiInterface/` — 接口与 DTO，共用命名空间，见 `MemApi/AGENTS.md`。
- `Modules/` — `IModule` / `IModuleStartup` / `ModuleManager` / `ModuleInfo`，以及完整帧发布后调用的 `ICombatFrameTargetSelector`、活动 ACR 的只读AoE建议接口 `IAoeTargetingProvider`。
- `OnlineData/` — `OnlineDataCenter` 提供AoE 技能、坦克死刑技能、无敌状态和停手状态的独立 ID 名单；`OnlineJsonResource<T>` 后台刷新、校验并保存最后有效数据，消费者只读快照。`EnemyAoeRecorder` 单独保存本地观察到的全队AoE。由真实插件入口启动，随 Core 卸载停止。
- `Services/` — `Clock`、`IComputeClock`、`FrameworkDispatcher`、`TimerManager`、`PotionItemResolver`。`Clock` 同时实现 `IClock`（环境时基，模拟器会整体替换）与 `IComputeClock`（计算耗时，永不被替换）；两者在 `AddCore` 里手工映射到同一实例，因为 `[Service(typeof(X))]` 只能表达一个服务类型。任何"给搜索算预算"的代码必须依赖 `IComputeClock`——依赖 `IClock` 会在模拟器里退化成"时间不走"（`PlanDeadline` 永不到期，且没有任何读数报警）。
- `Windows/` — 窗口壳、`IWindowHost`、`RotationOverlayRenderer`、`OverlayGrid`。

## Di

- `AddCore` 顺序固定：Dalamud 单服务 → `[Service]` 与 MemApi 适配器 → 手工注册 → `Configuration` 工厂 → `[Module]`；改顺序会改变"后注册覆盖先注册"的语义。
- 三个 `partial void` 钩子由源生成器补（`AddGeneratedDalamudServices` / `AddGeneratedServices` / `AddGeneratedModules`）；扫不到目标就不产出、钩子空着也合法——服务静静不注册、编译零警告。

## 每帧与线程

- `IFrameworkUpdate` = `Priority` + `OnFrameworkUpdate`；`App` 升序缓存后逐项 try/catch，一个服务失败不带走本帧其余服务。`IFrameworkUpdateSuppression` 按被收集实例的**具体类型**排除某个每帧服务（线上不注册），不是"跳过某优先级"的开关。
- 时间只有两个入口（AEAS0008 是 Error 级）：帧内 `frame.Header.SampledAtMs`，帧外注入 `IClock`；`Stopwatch` / `TickCount64` 跨时基会让步骤预算静默失效。`Clock` 是唯一被放行的 `Stopwatch` 持有者，它把同一个计时器同时交成 `IClock`（环境时基）与 `IComputeClock`（计算耗时）——**搜索预算必须走后者**，否则模拟器替换 `IClock` 之后预算拿不到会走的读数。
- `FrameworkDispatcher.Post` 永不内联，唯一排空点是它的 `OnFrameworkUpdate`；`SwitchToFrameworkThread()` 返回 `FrameworkThreadHandoff`；未 `MarkFrameworkThread` 就调用会同步抛。
- `TimerManager` 是单线程最小堆，`Wait(int)` 返回 `TimerDelay`；全文没有锁，`EnsureFrameworkThread` 必须留着——跨线程不崩，而是静默丢定时器。
- 单线程是编译期约束：`AEAS0010` 禁线程与阻塞等待、`AEAS0011` 禁互斥原语（豁免只允许 `[SuppressMessage]`，清单见 `src/AEAssist4.Analyzers/AGENTS.md`）。离开框架线程的通道只有后台 IO：`DebugRpcServer`、`OnlineDataCenter`、`OnlineJsonResource`、`EnemyAoeRecorder` 的恢复、`AtomicJsonStore` 的写循环。

## Async

- 公共异步出口返回 `ContextFreeTask`，不返回 `Task`；两个例外：`SwitchToFrameworkThread()` → `FrameworkThreadHandoff`、`TimerManager.Wait()` → `TimerDelay`。它只保证"await 这个类型时不捕获"，方法体里每个 `await` 仍受 CA2007 约束；`AsTask()` 会把裸 `Task` 交出去，断掉保证。

## Log

- `CoreLogger` 与 `LogGates`（`LogChangeGate` / `LogKeyChangeGate` / `LogPeriodicGate` / `LogKeyPeriodicGate` / `LogOnceSet`）；主日志 async sink 满了是静默丢行，热路径先 `CoreLogger.IsDebugEnabled && gate.ShouldLog(...)` 再拼字符串。
- 门控只准框架线程用；状态放调用方实例字段；`nowMs` 由调用方传入；key 是 `int`；换 rotation / resume / restart 时 Reset，否则退化成"每进程一次"。`Initialize(logDir)` 之后 `SetMinimumLevel` 才有效，`Shutdown()` 漏了会丢最后一段日志。

## Diagnostics

- `DebugRpcServer`：线程池接受、不 await 处理；`SemaphoreSlim(4)`，第 5 个回 429。取值在框架线程（`Post` + `WaitAsync(2000ms)`），超时回 503 `framework-thread-timeout`；`Project` 里不许阻塞、磁盘 I/O、`await`。并发槽位在读完请求之后才拿，否则关连接会发 RST 而不是 FIN。
- `Start()` 绝不外抛（穿出去即插件加载失败）：绑失败只写 `state.Status` 并打 Error；端口取配置，不做端口扫描。
- `DebugHttpProtocol` 分开 `Incomplete` 与 `Malformed`，`ReadRequest` 绝不抛；单行 8 KB、头块 16 KB、body 64 KB；只认 `GET` / `POST` + `Content-Length`（按字节）。
- 逐 section 隔离故障；`Project` 返回 `false` 是 `NotPublished`、抛异常是 `ProviderFault`；超 `MaxSectionBytes` 的整段换不可用标记。section 重名不抛（先注册的胜出、后者记 Warning）。加 section 在模块侧实现 `IDebugStateProvider` + `[Service(typeof(IDebugStateProvider))]`，唯一例外是 `runtime`；`DebugLogLevelController` 改级别必须双向镜像 `CombatRoutine.VerboseLog`。

## Localization

- `LocalizationService` 类名不叫 `Localization`（规避 CS0118）；`zh*` → `zh-cn.json`，其余 `{lang}.json`，缺失回退 `en.json`，再缺返回 key。
- 语言切换由 `LanguageChanged` 驱动、重建投递到框架线程：`_externalSources` 就地增删，两线程同碰 `Dictionary` 会索引错乱且不抛。坏 JSON 是"跳过 + 点名"（带资源名与包名的 Warning），抛出去会掀翻卸载路径。

## Modules

- `[Module]` 标在 `IModule` 上 → `AddSingleton<IModule, T>()`；标在 `IModuleStartup` 上 → 生成器实例化并调 `ConfigureServices`。没有"外部模块"加载能力。
- `Register` 只入表；`Initialize` 按 `Info.Order` 排序并选中第 0 个（忘 `Initialize` 等于没有当前模块）；`SelectModule` 对同一 index 直接 return。
- `ModuleManager` 是 `IFrameworkUpdate`（优先级 6），逐模块 `Update()` 与聊天消息 try/catch，异常只进日志、界面没有提示。`ModuleInfo.LocKey` 是 i18n 键。

## Windows

- `Window` 子类（`MainWindow` / `ConfigWindow`）必须 `internal sealed` + `[Service]` + `AEAssist4.Framework.Windows`（AEAS0005）；标题固定：`"AEAssist4##MainWindow"`、`"AEAssist4 Settings###ConfigWindow"`，`###` 之后才是窗口 ID。
- `WindowSystem.Draw()` 进程外永久阻塞（无异常无日志）→ `IWindowHost` 可替换；窗口清单只有 `CoreEntry` 一处。`ConfigWindow` 改动立刻 `_configuration.Save`，调试开关改完当帧 `Start()` / `Stop()`。
- `RotationOverlayRenderer` 是唯一非 `Window` 的 `[Service]` 渲染器：落盘节流 ≥500ms 且只在框架线程（`OverlayLayoutFlush`），绝不在 `Draw()` 里落盘；`OverlayGrid.Split` 列数至少 1；`Omitted` 静默不画；GCD 复唱与 `ActionId == 0` 不画冷却与充能。
- `HotkeyIconSkin` 是浮层与面板热键页**共用**的格子外观（图标 + 三张边框图 + 底部键位角标）；它不 `using` 模块命名空间，所以放在这里不越过 Framework 与 Modules 的分界。新增格子外观改它，不要在两处各画一遍。
- 用 `ImRaii` / `ImGuiEx.Primitives` 管 Begin/End（AEAS0009）；构造注入 `Configuration`，不用 `[PluginService]`。

## Extension

- `IBattleCharaExtensions`：`IsDead` 纯计算；`IsBoss` / `IsDummy` 转发 `IMemApiCombat`（`NameId` 541 只在 `MemApiCombat`）。角色判定不在 Core 暴露扩展方法，需要时读 `PlayerSnapshot.Role` / `PartyMemberSnapshot.Role`。
- 第一个参数可空、内部返回安全值；`App.Resolve<T>()` 每次都过容器，热路径改成构造注入一次。

## 命名

- `Configuration` 在 `AEAssist4.Config`、`LocalizationService` 在 `AEAssist4.Framework.Localization`：类型名不与命名空间末段同名，避免 CS0118；命名空间段不用厂商名（`...Dalamud` 会遮蔽 `Dalamud.*`）。

## 验证

```powershell
dotnet build src/AEAssist4
```
