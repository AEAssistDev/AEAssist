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

宿主解决方案 `AEAssist4.sln` 含 11 个工程（`src/` 6 个、`test/` 5 个）。ACR 解决方案 `acr/AEAssist.ACR.sln` 含 18 个工程（`src/` 9 个、`tools/` 6 个、`test/` 3 个），单仓形态下以 `ProjectReference`（`Private=false`）引用宿主工程，独立仓形态下替换为宿主编译产物（见 `acr/README.md`）。

构建配置为 `Debug` / `Release`，平台为 `x64`。产物输出到根目录 `Output/`：`Output/<配置>/` 下分 `AEAssist4/`（Loader，Core 在其 `AEAssist4/` 子目录）、`ACR/`（各入口包与职业包）、`Simulator/`，日志位于 `Output/<配置>/Log/<AEAssist4|Simulator>/`；工具固定输出到 `Output/Tools/`（与配置无关）。宿主与 ACR 构建必须使用相同 `-c`。

### 宿主工程（`AEAssist4.sln`）

| 工程 | 产物 | 职责 |
|---|---|---|
| `src/AEAssist4` | 插件主体 DLL | Core：入口、DI 组合根、`Framework/`、`Modules/` |
| `src/AEAssist4.Loader` | 插件入口 DLL | `IDalamudPlugin` 壳，零 Core 编译期依赖，纯反射 + 可回收 ALC 加载 Core |
| `src/AEAssist4.CombatRoutine.Contracts` | 共享契约 DLL | ACR 与宿主之间的 ABI（含 `CombatRoutineContractVersion` 显式版本握手、作者 UI、帧纯值类型、`Timeline/` 下的 `TimelineSchedule`/`TimelineScheduleReader`/`TimelineDocumentValidator`/`CombatTimeline`/`TimelineResponsePayload`） |
| `src/AEAssist4.JobPack.Contracts` | 职业包契约 DLL | 职业包 ABI：`IJobPack` / `IJobWorld`（含可选 `IJobSimulationHooks`、`CustomGaugeFieldMetadata`）/ `IJobClient` / `IJobGaugeSource`、`JobGaugeModel`、`JobProbeLines`、`JobPackRegistry`；不引用 Core 与 Simulation |
| `src/AEAssist4.Analyzers` | 分析器 DLL | 11 条诊断（`AEAS0001`–`AEAS0011`）+ 3 个源生成器（DI 注册与模块启动） |
| `src/AEAssist4.ImGuiEx` | 类库 | ImGui 封装：`Primitives/`（DPI 换算与 `ImRaii` 作用域）、`Layout/`、`Controls/`、`Safety/`；不引用 Core |
| `test/AEAssist4.Simulation` | 类库 | 模拟战斗世界（零 Dalamud/Lumina 依赖）：模拟环境下唯一可变战斗状态所有者，实现 `ICombatFrameSnapshotSource` 与 `IMemApiAction` |
| `test/AEAssist4.Simulator.Mocks` | 类库 | 独立纯库：Dalamud 服务 Mock、MemApi 替身、`WorldGameObject` 与 `SimulatorEnvironment` |
| `test/AEAssist4.Simulator` | WinExe | 职业无关的离线模拟器：窗口壳与 `--combat-smoke` / `--headless-smoke` 验证，组合 Core、`Simulation` 与 `Simulator.Mocks` |
| `test/AEAssist4.HostTestKit` | 类库 | 跨程序集公开测试面：无头 harness 与夹具（含合成包 `TestJobPack`） |
| `test/AEAssist4.CombatRoutine.Tests` | 测试 | 宿主侧契约、调度、线程、生命周期、UI 与分析器测试 |

### ACR 半边工程（`acr/AEAssist.ACR.sln`）

| 工程 | 产物 | 职责 |
|---|---|---|
| `acr/src/AEAssist.ACR.BardAI` | ACR 包 DLL | 诗人入口包（内含 `Planning/` 规划内核、策略与排班数据） |
| `acr/src/AEAssist.ACR.MachinistAI` | ACR 包 DLL | 1–100 级 PvE 机工士入口包 |
| `acr/src/AEAssist.ACR.WhiteMageAI` | ACR 包 DLL | 1–100 级 PvE 白魔法师入口包 |
| `acr/src/AEAssist.ACR.WarriorAI` | ACR 包 DLL | 1–100 级 PvE 战士入口包 |
| `acr/src/AEAssist4.ACR.Common` | 共享辅助库 DLL | 四个 ACR 包共用的纯值查询与守卫辅助库（随包发布） |
| `acr/src/AEAssist4.JobPack.Bard` | 职业包 DLL | 诗人职业内容（程序集 `BardAI.jobpack`，含 `Generated/Facts.g.cs`） |
| `acr/src/AEAssist4.JobPack.Machinist` | 职业包 DLL | 机工士职业内容（程序集 `MachinistAI.jobpack`） |
| `acr/src/AEAssist4.JobPack.WhiteMage` | 职业包 DLL | 白魔法师职业内容（程序集 `WhiteMageAI.jobpack`） |
| `acr/src/AEAssist4.JobPack.Warrior` | 职业包 DLL | 战士职业内容（程序集 `WarriorAI.jobpack`） |
| `acr/tools/AEAssist4.BardAI.Trainer` | Exe | 诗人离线训练、评估与端到端验收（`ai-run` / `facts-export` / `eval kpi`） |
| `acr/tools/AEAssist4.BardAI.Research` | 类库 | 离线研究搜索与截止期规划探索工具库，不随生产包发布 |
| `acr/tools/AEAssist4.CombatRoutine.DataPipeline` | Exe | FFLogs 数据管道：共识轴、队友 buff 分布与 DoT 时钟复核 |
| `acr/tools/AEAssist4.CombatRoutine.Training` | 类库 | 通用训练库：保真测量、机制 profile 与职业无关训练宿主 |
| `acr/tools/AEAssist4.JobFacts.Codegen` | Exe | 由 `facts.json` 生成 `Facts.g.cs` 并提供 `--verify` 逐字节校验 |
| `acr/tools/AEAssist4.Timeline.Validator` | Exe | 时间轴与副本轴离线校验（委托共享 `TimelineDocumentValidator`） |
| `acr/test/AEAssist4.CombatRoutine.AcrTests` | 测试 | ACR 侧契约、四个生产职业包与规划内核测试 |
| `acr/test/AEAssist4.CombatRoutine.Fidelity` | 测试 | 事件级保真度重放测试 |
| `acr/test/AEAssist4.CombatRoutine.Benchmarks` | Exe | 分配基线性能门禁 |

## 依赖边界

- **Loader 不引用 Core**：运行时以流式读入 `<插件目录>/AEAssist4/AEAssist4.dll` 进可回收 ALC；`CoreBridge.OnResolving` 优先复用 Default 上下文已加载的 Dalamud/Lumina/ImGui，入口签名仅使用 Dalamud/BCL 类型。
- **Core 引用**：`CombatRoutine.Contracts`、`JobPack.Contracts`、`ImGuiEx`、`Analyzers`（编译期）。
- **宿主与职业包解耦**：宿主不引用任何 `acr/` 工程。`JobPackCatalog` 扫描 `<ACR 根>/<目录名>/<目录名>.jobpack.dll`，为每个目录创建独立可回收 `JobPackAssemblyLoadContext` 流式加载并注册进 `JobPackRegistry`；热重载或删除目录时先 `Unregister` 再卸载旧 ALC。框架层仅按 `JobId` / `JobGaugeKind` 查表；入口 ALC 通过 `JobPackCatalog.TryResolvePackAssembly` 按包目录复用同代次职业包程序集。详见 [contracts/job-pack-v1.md](contracts/job-pack-v1.md)。
- **ACR 包依赖**：`Contracts` 与自身 `JobPack` 均以 `Private=false` 引用（不复制宿主 DLL 进包目录）；`AEAssist4.ACR.Common` 随包发布。包产出于 `Output/<配置>/ACR/{目录名}/{目录名}.dll`。
- **Simulation 零 Dalamud 依赖**：`AEAssist4.Simulation` 只引用 Core、`CombatRoutine.Contracts` 与 `JobPack.Contracts`。Dalamud 对象接口适配集中在 `test/AEAssist4.Simulator.Mocks`。
- **时间轴类型共享**：`TimelineSchedule`、`TimelineScheduleReader`、`TimelineDocumentValidator`、`CombatTimeline` 与 `TimelineResponsePayload` 均在 `CombatRoutine.Contracts` 内，宿主与 ACR 天然共享同一类型身份。

### Core 内部目录分工

- **顶层**：`App`（静态门面与唯一 `IFramework.Update` 订阅点）、`CoreEntry`（两个 `Initialize` 重载汇聚点）、`IDalamudHost` / `DalamudServiceHost`、`Resources/`。
- **`Config/`**：`Configuration`、`CombatRoutineSettings`、`UpdatePriorities`、`loc/`（i18n JSON）。
- **`Framework/`**：15 个子目录——`Async/`、`Automation/`、`Di/`、`Diagnostics/`、`Extension/`、`JobPack/`、`Lifecycle/`、`Localization/`、`Log/`、`MemApi/`、`MemApiInterface/`、`Modules/`、`OnlineData/`、`Services/`、`Windows/`。`Windows/` 通过通用动态浮层接口 `IUiOverlayRenderer` 与业务模块解耦，不引用模块命名空间。
- **`Modules/`**：6 个业务模块目录——`Actions/`、`Automation/`、`CombatRoutine/`、`Home/`、`OnlineData/`、`TargetSelector/`（目录名不参与命名空间）。`RotationOverlayRenderer` 位于 `Modules/CombatRoutine/Ui/`，实现 `IUiOverlayRenderer` 并经容器 `IEnumerable<IUiOverlayRenderer>` 接入 `CoreEntry`。

## 三条接入路径

1. **线上**：Dalamud 加载 `AEAssist4.Loader` → `Plugin` 注入 Dalamud 服务 → `CoreBridge.Load()` 流式加载 Core 并反射 `CoreEntry.Initialize` → Core 组装 `DalamudServiceHost` → `ServiceRegistrar.Build(host)`。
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

手工注册仅三条：`services.AddSingleton(host)`、`ICombatRoutineService` 单例转发、反序列化后的 `Configuration`。静态门面 `App` 持有 `IServiceProvider`（`Resolve<T>()` / `GetServices<T>()` / `Loc(key)`）供 ImGui 热路径访问。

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

槽位 2 与 4 为保留空槽，不复用。目标选择器经 `ICombatFrameTargetSelector` 消费同一战斗帧，在时间轴与调度器之前更新已确认硬目标（见 [target-selector.md](target-selector.md)）。

## 游戏数据访问层

- `Framework/MemApiInterface/`：`IMemApiXxx` 接口与纯值 DTO（无 `unsafe`），业务代码只注入接口。
- `Framework/MemApi/`：真实适配器，Core 内唯一直接访问 Dalamud / FFXIVClientStructs 内存结构的位置。

生成器对非每帧服务生成 `AddSingleton<IMemApiXxx, MemApiXxx>`，模拟环境按接口替换。

**环境面清单**：切换运行环境必须提供的四类通道为读世界（`ICombatFrameSnapshotSource`）、动作机制（`IMemApiAction`）、帧外标量（`IMemApiAura`、`IMemApiClient`）与时钟（`IClock`）。逐适配器归属与降级形态见 `test/AEAssist4.Simulator.Mocks/SimulatorEnvironment.cs` 与 [combat-routine-simulator-fixtures.md](combat-routine-simulator-fixtures.md)。

## ACR 子系统

ACR 是受信任的同进程内部 DLL，宿主不实现安全沙箱、签名或程序集黑名单。正确性由以下机制保证：

- **显式 ABI 握手**：`CombatRoutineContractVersion`（`Current = 1`、`MinSupported = 1`）与 `[assembly: CombatRoutinePackage(..., ContractVersion = ...)]`，版本不兼容直接拒载。
- **可回收热重载**：collectible ALC + 整目录原子发布 + break-before-make（先彻底关闭并卸载旧加载，再流式读取新 DLL）。详见 `src/AEAssist4/Modules/CombatRoutine/AGENTS.md`。
- **宿主运行前提与执行窗口**：见 [combat-routine-package-authoring.md](combat-routine-package-authoring.md)。
- **容量与发布门禁**：见 [combat-routine-capacity-and-overflow.md](combat-routine-capacity-and-overflow.md) 与 [combat-routine-release-baseline.md](combat-routine-release-baseline.md)。
