# AEAssist4 — 插件核心业务库（Core）

Core 不实现 `IDalamudPlugin`。宿主与 Core 之间的契约面只有 `IDalamudHost` 与 `CoreEntry.Initialize` 的两个重载；Loader 不引用 Core，所以入口签名只许出现 Dalamud / BCL 类型。

## 本目录顶层类型

- `App` — 全局静态门面：`Resolve<T>()` / `GetServices<T>()` / `Loc()`，缓存 `IServiceProvider`、`BaseDirectory`、`LogDirectory`，持有 Core 唯一的 `IFramework.Update` 订阅点。
- `CoreEntry` — 两个 `Initialize`：Loader 反射路径收 Dalamud 服务后自建 `DalamudServiceHost`，Simulator 路径收 `IServiceCollection` + overrides；构造里注册模块、注册窗口、挂 `App.Shutdown`、把主窗口 `IsOpen` 置真。
- `IDalamudHost` — 宿主服务袋，包含AoE采集需要的 `IGameInteropProvider`。
- `DalamudServiceHost` — `UiBuilder` 由 `IDalamudPluginInterface` 派生，不单独传。
- `AssemblyInfo.cs` — 只有程序集 InternalsVisibleTo 属性，无顶层类型。

`DalamudServiceHost` 的构造参数比 `IDalamudHost` 的属性少一个，且其数量与顺序必须与 Loader 的 `EntrySignature` 一致。加宿主服务要同时改 `IDalamudHost`、`DalamudServiceHost`、`CoreEntry` 的 Loader 重载及 Loader 的转发链。

## 直属子目录

- `Config/` — 插件配置类、集中常量（`UpdatePriorities` / `ModuleOrder` / `ResourcePaths`）与 i18n 文案 `loc/{lang}.json`；只放配置，不放机制。
- `Framework/` — 机制层 `AEAssist4.Framework.*`：DI、MemApi、生命周期、窗口、日志、i18n 引擎、诊断。见 `Framework/AGENTS.md` 与 `Framework/MemApi/AGENTS.md`。
- `Modules/` — 业务模块，目录不参与命名空间：`CombatRoutine/`（ACR 宿主编排，见 `Modules/CombatRoutine/AGENTS.md`）、`Home/`（`HomeModule` + `AuthState`：`Unverified` 画输入框、`Verified` 画通过提示；判据是 `HomeModule.cs` 里的字面量 `"123456"`，对上才写 `Configuration.AuthKey` 并 `Save`）。
  - `TargetSelector/` — 独立的目标选择页、框架目标切换服务、通用排序、副本规则接口与温达斯亚历山大的绝对防御规则，见 [目标选择器](../../docs/target-selector.md)。
  - `OnlineData/` — 在线数据中心页面，展示同步状态、数据来源与可搜索的AoE 技能名单。
  - `Automation/` — 自动设置页，按辅助职业配置新月岛的副本技能。
- `Resources/` — 构建资源（技能图、图标框等），由 csproj `Content` 拷到输出目录。

## 组合与注册

- 组合根是 `Framework/Di/ServiceRegistrar`；`[Service]` 注册服务、`[Module]` 注册模块，注册代码由源生成器补齐，不手写 `AddSingleton`。
- ME.DI 只在 Core 内部使用，Loader 不碰容器。优先构造注入；只有 ImGui 热路径才用 `App.Resolve<T>()` / `App.Loc()`。
- `Configuration` 由工厂注册（`GetPluginConfig() as Configuration ?? new Configuration()`），不能改成 `[Service]`：反序列化要求无参构造，配置必须从宿主加载。
- 每个容器的单例由 `App.Shutdown` 按注册逆序 Dispose，所以服务要么无状态、要么幂等 `IDisposable`。

## 每帧管线

- 每帧逻辑实现 `IFrameworkUpdate`，`Priority` 取 `Config/UpdatePriorities.cs` 常量：0 `SyncContextDrain`（`FrameworkDispatcher`）、1 `Timer`（`TimerManager`）、3 `MemApiActionTracking`（`MemApiAction`，模拟环境排除该槽）、5 `CombatRoutine`（`CombatRoutineFrameCoordinator`）、6 `ModuleUpdate`（`ModuleManager`）、7 `OverlayLayoutFlush`（`RotationOverlayRenderer`）。2 与 4 是空槽，不复用；新编号追加到 7 之后。
- `App.Initialize` 按 `Priority` 升序缓存后每帧按序派发，逐项 try/catch：一个服务抛异常不带走本帧其余服务。
- 整个 Core 只有 `App` 订阅 `IFramework.Update`；别处写 `IFramework.Update +=` 是编译错误（AEAS0003）。
- 漏标 `[Service]` 的每帧服务能注入、能解析，但永远不被调用，编译零警告——"`Update` 从不执行"先查注册与 `IEnumerable<IFrameworkUpdate>`。回归网 `UpdatePipelineTests`。

## 窗口与浮层

- `Window` 子类必须落在 `Framework/Windows/`、`internal sealed`、标 `[Service]`（AEAS0005），标题带 `###` 固定 ImGui ID。
- 注册窗口只有 `CoreEntry` 一处：`IWindowHost.Add(MainWindow)`、`Add(ConfigWindow)`，然后把 `IWindowHost.Draw` 与 `RotationOverlayRenderer.Draw` 并列挂到 `IUiBuilder.Draw`。只把 `IsOpen` 置位而不注册窗口，"打开设置"点不动。
- 战斗浮层不是 `Window`：窗格数量是运行期数据（作者声明几个就画几个）。

## 配置

- `Configuration` 在命名空间 `AEAssist4.Config`（类型名与命名空间末段不同名，规避 CS0118）：`Version`、`AuthKey`、`CombatRoutine`、`TargetSelector`、`DebugRpc`、`Probe`；持久化经 `IPluginConfiguration`。
- ACR 的宿主级设置全部进 `CombatRoutineSettings`，不往 `Configuration` 上摊；`DebugRpc` 与 `Probe` 是插件级两段，与 ACR 并列。
- `PotionStat` 的枚举值就是 `ItemFood.Params[0].BaseParam.RowId`，可直接强转，不改现有值；`PotionChoices` 为 0 或缺失 = 还没选，读取方按 `_configuration.CombatRoutine?.PotionChoices` 容忍缺失段落。
- `DebugRpcSettings.Enabled` 默认 false、`Port` 默认 27183，不做端口扫描；`ProbeSettings` 默认开，`SampleIntervalMs` 1000、`IncludeStatuses` true。
- "一处定义、多处引用"的常量放 `Config/`，加新文件并登记：`UpdatePriorities` 编号追加不复用，`ModuleOrder` 新模块必须登记。

## i18n 与线程

- 点分文本 id + 按语言查表：`App.Loc("combat.enabled")`，文案在 `Config/loc/{lang}.json`，嵌入资源前缀 `AEAssist4.Config.loc.`。`zh*` → `zh-cn.json`，其余 `{lang}.json`，缺失回退 `en.json`，再缺返回 key 本身。
- 每个 `App.Loc` 调用点后跟一行中文注释写出显示的文案；ACR 的 `LabelKey` / `TabNameKey` 声明同样。字符串字面量不得含中文（AEAS0001）。
- 框架线程没有 ambient `SynchronizationContext`：CA2007 在 `src/AEAssist4` 与模拟器里是编译错误，每处 `await` 显式 `ConfigureAwait(false)`；Core 公共异步出口返回 `ContextFreeTask`。回框架线程用 `dispatcher.Post` 或 `await dispatcher.SwitchToFrameworkThread()`，续体由 awaiter 直接投队列，是保证而不是概率。
- ACR 热重载会在框架线程上同步等待，漏写 `ConfigureAwait(false)` 会在那条链上死锁，只有游戏内与模拟器能复现。

## 验证

```powershell
dotnet build src/AEAssist4
```
