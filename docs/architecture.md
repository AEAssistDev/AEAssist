# AEAssist4 架构

AEAssist4 是基于 Dalamud 的 FFXIV 插件，IoC 使用 `Microsoft.Extensions.DependencyInjection`，游戏数据访问收敛在 MemApi 层，UI 统一走 `AEAssist4.ImGuiEx`。文档索引见 [README.md](README.md)。

## 架构图

| 图 | 图源 | 渲染产物 |
|---|---|---|
| 整体框架架构图 | [framework-architecture.mmd](diagrams/framework-architecture.mmd) | [.svg](diagrams/framework-architecture.svg) |
| 单帧逻辑时序图 | [combat-routine-frame.mmd](diagrams/combat-routine-frame.mmd) | [.svg](diagrams/combat-routine-frame.svg) |
| ACR 架构图 | [acr-architecture.mmd](../acr/docs/diagrams/acr-architecture.mmd) | [.svg](../acr/docs/diagrams/acr-architecture.svg) |

图源是唯一出处，改图后按 [diagrams-and-guides.md](conventions/diagrams-and-guides.md) 重新渲染 SVG。

## 工程组成

宿主解决方案 `AEAssist4.sln` 与 ACR 解决方案 `acr/AEAssist.ACR.sln` 通过 `ProjectReference` 联动。外部策略同样引用宿主开源工程，不引用 Core 实现。

构建配置为 `Debug` / `Release`，平台为 `x64`。产物输出到根目录 `Output/`：`Output/<配置>/` 下分 `AEAssist4/`（Loader，Core 在其 `Core/` 子目录）、`ACR/`（各入口包与私有依赖）、`Simulator/`，日志位于 `Output/<配置>/Log/<AEAssist4|Simulator>/`；工具固定输出到 `Output/Tools/`（与配置无关）。宿主与 ACR 构建必须使用相同 `-c`。

### 宿主工程（`AEAssist4.sln`）

| 工程 | 产物 | 职责 |
|---|---|---|
| `src/AEAssist4` | 插件主体 DLL | Core：入口、DI 组合根、`Framework/`、`Modules/` |
| `src/AEAssist4.Loader` | 插件入口 DLL | `IDalamudPlugin` 壳，零 Core 编译期依赖，纯反射 + 可回收 ALC 加载 Core；`Updater/` 在加载前从 COS 清单就地更新 OssRelease 与 ACR |
| `tools/AEAssist4.ReleaseTool` / `.Core` | WPF Exe / 纯逻辑类库 | 版本发布工具：生成发布清单、对比云端、按序上传 COS 并清理旧文件；CLI 入口同一程序集 |
| `src/AEAssist4.CombatRoutine.Contracts` | 共享契约 DLL | ACR 与宿主之间的 ABI（含 `CombatRoutineContractVersion` 显式版本握手、作者 UI、帧纯值类型、`Timeline/` 下的 `TimelineSchedule`/`TimelineScheduleReader`/`TimelineDocumentValidator`/`CombatTimeline`/`TimelineResponsePayload`） |
| `src/AEAssist4.Jobs` | 宿主纯库 | 23 个内置职业及公共接口：`IJobDefinition` / `IJobWorld`（含可选 `IJobSimulationHooks`、`CustomGaugeFieldMetadata`）/ `IJobClient` / `IJobGaugeSource`、`JobGaugeModel`、`JobProbeLines`、`JobCatalog`；不引用 Core 与 Simulation |
| `src/AEAssist4.Timeline.Scripting` | 脚本编译与沙箱 DLL | 时间轴 `scripts[]` 加载期 Roslyn 动态编译、安全扫描、SHA-256 缓存与可回收 `TimelineScriptLoadContext`；仅引用 `Contracts` 与 Roslyn |
| `src/AEAssist4.Analyzers` | 分析器 DLL | 11 条诊断（`AEAS0001`–`AEAS0011`）+ 3 个源生成器（DI 注册与模块启动） |
| `src/AEAssist4.ImGuiEx` | 类库 | ImGui 封装：`Primitives/`（DPI 换算与 `ImRaii` 作用域）、`Layout/`、`Controls/`、`Safety/`、`Automation/`；不引用 Core |
| `test/AEAssist4.Simulation` | 类库 | 模拟战斗世界（零 Dalamud/Lumina 依赖）：模拟环境下唯一可变战斗状态所有者，实现 `ICombatFrameSnapshotSource` 与 `IMemApiAction` |
| `test/AEAssist4.Simulator.Mocks` | 类库 | 独立纯库：Dalamud 服务 Mock、MemApi 替身、`WorldGameObject` 与 `SimulatorEnvironment` |
| `test/AEAssist4.Simulator` | WinExe | 职业无关的离线模拟器：窗口壳与 `--smoke` / `--combat-smoke` / `--headless-smoke` / `--ui-test` 验证，组合 Core、`Simulation` 与 `Simulator.Mocks` |
| `test/AEAssist4.HostTestKit` | 类库 | 跨程序集公开测试面：无头 harness 与夹具 |
| `test/AEAssist4.CombatRoutine.Tests` | 测试 | 宿主侧契约、调度、线程、生命周期、UI 与分析器测试 |

### ACR 半边工程（`acr/AEAssist.ACR.sln`）

| 工程 | 产物 | 职责 |
|---|---|---|
| `acr/src/AEAssist.ACR.<Job>AI` | 23 个 ACR 入口 DLL | 各职业的优先级规则、设置、UI 与时间轴联动 |
| `acr/src/AEAssist4.ACR.Common` | 共享辅助库 DLL | 生产包共享的纯值查询、纯优先级引擎与守卫辅助库（随包发布） |
| `acr/tools/AEAssist4.Timeline.Validator` | Exe | 时间轴与副本轴离线校验及无头 ACR 验证（委托共享 `TimelineDocumentValidator`） |
| `acr/test/AEAssist4.CombatRoutine.AcrTests` | 测试 | ACR 侧契约、23 个生产策略、时间轴与全链路仿真测试 |
| `acr/test/AEAssist4.CombatRoutine.Benchmarks` | Exe | 分配基线性能门禁 |

## 依赖边界

- **Loader 不引用 Core**：运行时以流式读入 `<插件目录>/Core/AEAssist4.dll`（兼容旧式 `AEAssist4/AEAssist4.dll`）进可回收 ALC；`CoreBridge.OnResolving` 优先复用 Default 上下文已加载的 Dalamud/Lumina/ImGui，入口签名仅使用 Dalamud/BCL 类型。
- **运行时自动更新**：Loader 在加载 Core 前读取 COS `versions.json` 并让用户选择版本（默认最新，可回退），按选中版本的 `manifest.json` 就地更新 `Core/`、`TimelineSkills/` 与 ACR 包（含 `.acr-source.json` 的外部包除外）；失败保留选择窗口，不自动加载旧版本，用户可重试或恢复切换前版本。索引/清单契约见 [contracts/auto-update-manifest-v1.md](contracts/auto-update-manifest-v1.md)，流程见 [runtime-auto-update.md](runtime-auto-update.md)。
- **Core 引用**：`CombatRoutine.Contracts`、`AEAssist4.Jobs`、`ImGuiEx`、`Timeline.Scripting`、`Analyzers`（编译期）。
- **职业定义与策略独立**：宿主不引用任何 `acr/` 工程。Core 和模拟世界通过只读 `JobCatalog` 按 `JobId` 或 `JobGaugeKind` 查询内置定义。重载 ACR 只替换策略，不影响职业事实、动作表和量谱。详见 [contracts/jobs.md](contracts/jobs.md)。
- **ACR 包依赖**：`Contracts` 与 `AEAssist4.Jobs` 均以 `Private=false` 引用（不复制宿主 DLL 进包目录）；`AEAssist4.ACR.Common` 随包发布。包产出于 `Output/<配置>/ACR/{目录名}/{目录名}.dll`。
- **Simulation 零 Dalamud 依赖**：`AEAssist4.Simulation` 只引用 Core、`CombatRoutine.Contracts` 与 `AEAssist4.Jobs`。Dalamud 对象接口适配集中在 `test/AEAssist4.Simulator.Mocks`。
- **时间轴类型共享**：`TimelineSchedule`、`TimelineScheduleReader`、`TimelineDocumentValidator`、`CombatTimeline` 与 `TimelineResponsePayload` 均在 `CombatRoutine.Contracts` 内，宿主与 ACR 天然共享同一类型身份。

### Core 内部目录分工

- **顶层**：`App`（静态门面与唯一 `IFramework.Update` 订阅点）、`CoreEntry`（Loader 和模拟器的 `Initialize` 重载汇聚点）、`IDalamudHost` / `DalamudServiceHost`、`Branding/`（Logo 嵌入 Core 程序集）。
- **`Config/`**：`Configuration`、`CombatRoutineSettings`、`UpdatePriorities`、`loc/`（i18n JSON）。
- **`Framework/`**：顶层 `RuntimePathLayout.cs` 统一解析运行期路径，以及 14 个子目录——`Async/`、`Automation/`、`Di/`、`Diagnostics/`、`Extension/`、`Lifecycle/`、`Localization/`、`Log/`、`MemApi/`、`MemApiInterface/`、`Modules/`、`OnlineData/`、`Services/`、`Windows/`。`Windows/` 通过通用动态浮层接口 `IUiOverlayRenderer` 与业务模块解耦，不引用模块命名空间。
- **`Modules/`**：6 个业务模块目录——`Actions/`、`Automation/`、`CombatRoutine/`、`Home/`、`OnlineData/`、`TargetSelector/`（目录名不参与命名空间）。`RotationOverlayRenderer` 位于 `Modules/CombatRoutine/Ui/`，实现 `IUiOverlayRenderer` 并经容器 `IEnumerable<IUiOverlayRenderer>` 接入 `CoreEntry`。

## 三条接入路径

1. **线上**：Dalamud 加载 `AEAssist4.Loader` → `Plugin` 注入 Dalamud 服务 → `RuntimeUpdateService` 按清单更新运行时（失败则继续旧版本）→ `CoreBridge.Load(runtimeRoot)` 流式加载 Core 并反射 `CoreEntry.Initialize` → Core 组装 `DalamudServiceHost` → `ServiceRegistrar.Build(host)`。
2. **离线**：`AEAssist4.Simulator` 直接引用 Core，先向 `IServiceCollection` 注册 `MockDalamudHost`，再调用 `CoreEntry.Initialize(services, overrides)` → `ServiceRegistrar.Register(services)` + `SimulatorEnvironment.Apply` 按环境面清单替换实现 → `BuildServiceProvider`。
3. **ACR 包**：宿主以流式加载 `Output/<配置>/ACR/{目录名}/{目录名}.dll` 进独立可回收 ALC，完成 `CombatRoutineContractVersion` 握手、声明冻结与容量校验后整目录原子发布。

## DI 组合根

组合根为 `src/AEAssist4/Framework/Di/ServiceRegistrar.cs`，提供 `Build(IDalamudHost)`（线上）与 `Register(IServiceCollection)`（离线，允许在 `Build` 前覆盖）。ME.DI 仅在 Core 内部使用。

`AddCore` 注册顺序固定：Dalamud 单服务提取 → `[Service]` 服务与 MemApi 适配器 → 手工注册 → `Configuration` 工厂 → `[Module]` 模块。三个源生成器补齐 `partial` 钩子：

| 钩子 | 生成器 | 扫描依据 |
|---|---|---|
| `AddGeneratedDalamudServices` | `DalamudHostServiceGenerator` | `IDalamudHost` 属性 |
| `AddGeneratedServices` | `ServiceRegistrationGenerator` | `[Service]` 类；实现 `IFrameworkUpdate` 的另补 `TryAddEnumerable(IFrameworkUpdate, 实现类)` |
| `AddGeneratedModules` | `ModuleStartupGenerator` | `[Module]` 标记的 `IModule` / `IModuleStartup` |

手工注册：`Build` 传入 `services.AddSingleton(host)`；`AddCore` 手工注册 `Clock` 双接口转发（`IClock` 与 `IComputeClock`）、`ICombatRoutineService` 单例转发、反序列化后的 `Configuration`。静态门面 `App` 持有 `IServiceProvider`（`Resolve<T>()` / `GetServices<T>()` / `Loc(key)`）供 ImGui 热路径访问。

## 每帧管线

整个 Core 仅 `App` 一处订阅 `IFramework.Update`（`AEAS0003`）。启动时按 `IFrameworkUpdate.Priority`（定义在 `Config/UpdatePriorities.cs`）排序缓存并每帧按序调用：

| 槽位 | 实现 | 每帧职责 |
|---|---|---|
| 0 | `FrameworkDispatcher` | 排空投递到框架线程的队列；`Post` 不内联 |
| 1 | `TimerManager` | 触发最小堆中的到期定时器并同步执行续体 |
| 3 | `MemApiAction` | 采集 `AnimationLock`；模拟环境下被 `IFrameworkUpdateSuppression` 排除 |
| 5 | `CombatRoutineFrameCoordinator` | 战斗循环唯一驱动入口：包侧观察 → `CombatRoutineService.ProcessFrame` |
| 6 | `ModuleManager` | 逐模块调用 `Update()`，单模块异常隔离 |
| 7 | `RotationOverlayRenderer` | 将拖动累积的窗格位置节流落盘（≥500ms），不读帧、不调度动作 |
| 8 | `CombatDtrBar` | 循环状态、临时停手、自动选敌开关或语言变化时刷新服务器信息栏 |

槽位 2 与 4 为保留空槽，不复用。目标选择器经 `ICombatFrameTargetSelector` 消费同一战斗帧，在时间轴与调度器之前更新已确认硬目标（见 [target-selector.md](target-selector.md)）。

## 游戏数据访问层

- `Framework/MemApiInterface/`：`IMemApiXxx` 接口与纯值 DTO（无 `unsafe`），业务代码只注入接口。
- `Framework/MemApi/`：真实适配器，Core 内唯一直接访问 Dalamud / FFXIVClientStructs 内存结构的位置。

生成器对非每帧服务生成 `AddSingleton<IMemApiXxx, MemApiXxx>`，模拟环境按接口替换。

**环境面清单**：切换运行环境必须提供的四类通道为读世界（`ICombatFrameSnapshotSource`）、动作机制（`IMemApiAction`）、帧外标量（`IMemApiAura`、`IMemApiClient`）与时钟（`IClock`）。逐适配器归属与降级形态见 `test/AEAssist4.Simulator.Mocks/SimulatorEnvironment.cs` 与 [combat-routine-simulator-fixtures.md](combat-routine-simulator-fixtures.md)。

## ACR 子系统

ACR 是受信任的同进程内部 DLL，宿主不实现安全沙箱、签名或程序集黑名单。正确性由以下机制保证：

- **显式 ABI 握手**：`CombatRoutineContractVersion`（`Current = 2`、`MinSupported = 1`）与 `[assembly: CombatRoutinePackage(..., ContractVersion = ...)]`，版本不兼容直接拒载。
- **可回收热重载**：collectible ALC + 整目录原子发布 + break-before-make（先彻底关闭并卸载旧加载，再流式读取新 DLL）。详见 `src/AEAssist4/Modules/CombatRoutine/AGENTS.md`。
- **宿主运行前提与执行窗口**：见 [combat-routine-package-authoring.md](combat-routine-package-authoring.md)。
- **容量与发布门禁**：见 [combat-routine-capacity-and-overflow.md](combat-routine-capacity-and-overflow.md) 与 [combat-routine-release-baseline.md](combat-routine-release-baseline.md)。
