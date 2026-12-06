# AEAssist4 架构

AEAssist4 是基于 Dalamud 的 FFXIV 插件，用 IoC 容器（`Microsoft.Extensions.DependencyInjection`）装配，游戏数据统一走 MemApi 封装层。本文回答“系统由什么组成、谁依赖谁、一帧里谁先谁后、ACR 的边界在哪”。文档索引见 [README.md](README.md)。

## 图

| 图 | 图源 | 渲染产物 |
|---|---|---|
| 整体框架架构图 | [framework-architecture.mmd](diagrams/framework-architecture.mmd) | [.svg](diagrams/framework-architecture.svg) |
| 单帧逻辑时序图 | [combat-routine-frame.mmd](diagrams/combat-routine-frame.mmd) | [.svg](diagrams/combat-routine-frame.svg) |

ACR 侧自己的架构图在 ACR 半边（`acr-architecture.mmd` / `.svg`），跟 ACR 文档一起走。

图源是唯一出处；改图后按 [diagrams-and-guides.md](conventions/diagrams-and-guides.md) 重新渲染 SVG。

## 工程组成

宿主解决方案 `AEAssist4.sln` 含 11 个工程：`src/` 6 个、`test/` 5 个。ACR 半边是自己的解决方案 `acr/AEAssist.ACR.sln`（18 个工程：`src/` 9、`tools/` 6、`test/` 3），单仓形态下用 `ProjectReference` 引用宿主工程，抽仓时换成宿主编译产物，见 `acr/README.md`。
时间轴没有自己的工程：`TimelineSchedule`（纯值）、`TimelineScheduleReader`（解析）、`TimelineDocumentValidator`（schema v3 共享校验器）与 `CombatTimeline`（通用查询）都住在 Contracts 的 `Timeline/` 里，所以包与宿主本来就共享同一份类型身份。

构建产物按配置分层（仅 `Debug` / `Release`，平台 `x64`，`Experimental` 已移除）：`Output/<配置>/` 下放 `AEAssist4/`（Loader，Core 在它的 `AEAssist4/` 子目录）、`ACR/`（4 个生产入口包与对应职业包）、`Simulator/`，日志集中在 `Output/<配置>/Log/<AEAssist4|Simulator>/`；工具与配置无关，固定在 `Output/Tools/`。宿主与 ACR 两条构建命令要用同一个 `-c`，否则宿主找不到同配置的包。

| 工程 | 产物 | 职责 |
|---|---|---|
| `src/AEAssist4` | 插件主体 DLL | Core：入口、DI 组合根、`Framework/`（引擎）、`Modules/`（业务模块） |
| `src/AEAssist4.Loader` | 插件入口 DLL | `IDalamudPlugin` 壳，对 Core 零编译期依赖，纯反射 + 可回收 ALC 加载 Core |
| `src/AEAssist4.CombatRoutine.Contracts` | 共享契约 DLL | ACR 与宿主之间的稳定 ABI（含 `CombatRoutineContractVersion` 版本握手与共享 `TimelineDocumentValidator`），不依赖任何运行时工程（分析器仅编译期） |
| `src/AEAssist4.JobPack.Contracts` | 共享契约 DLL | 职业包 ABI：`IJobPack` / `IJobWorld`（含可选 `IJobSimulationHooks` 与 `CustomGaugeFieldMetadata`）/ `IJobClient` / `IJobGaugeSource`、世界数据模型、`JobProbeLines`、`JobPackRegistry`；不引用 Core 与 Simulation |
| `src/AEAssist4.Analyzers` | 分析器 DLL | 11 条编码诊断（`AEAS0001`–`AEAS0011`）+ 3 个源生成器（补 DI 注册与模块启动），附自动化单元测试 |
| `src/AEAssist4.ImGuiEx` | 类库 | ImGui 安全封装：`Primitives/` 一对一替换裸调用、提供零分配作用域并做 DPI 换算，另有布局、控件与集中颜色；不引用 Core |
| `src/AEAssist.ACR.BardAI`（`acr/src/`） | ACR 包 DLL | 诗人包：已收纳原 `AEAssist4.CombatRoutine.Ai` 规划内核，L1 精确收益贪心选候选，时机类判据由 `Policy/` 下的排班数据（`SchedulePlan` + `BardPolicyParameters`）交出；只引用宿主工程、共享辅助库与诗人职业包 |
| `src/AEAssist.ACR.MachinistAI`（`acr/src/`） | ACR 包 DLL | 1–100 级 PvE 机工士包：单体与 AoE 手写循环 |
| `src/AEAssist.ACR.WhiteMageAI`（`acr/src/`） | ACR 包 DLL | 1–100 级 PvE 白魔法师包：治疗、团减与输出循环 |
| `src/AEAssist.ACR.WarriorAI`（`acr/src/`） | ACR 包 DLL | 1–100 级有效等级 PvE 战士包：单体、AoE、兽魂、爆发与自保 |
| `src/AEAssist4.ACR.Common`（`acr/src/`） | 共享辅助库 DLL | 四个生产 ACR 共用的纯值查询与通用守卫辅助库（`ActionReadyQuery` / `PartyQuery` / `RaidBuffQuery` / `RangedMitigationQuery` / `RoutineGuard` / `TargetQuery`） |
| `src/AEAssist4.JobPack.Bard`（`acr/src/`） | 职业包 DLL | 诗人的职业内容：动作表、量谱模型、规则表、事实（`Generated/Facts.g.cs`）、`WORLD` 行职业段；程序集 `BardAI.jobpack`，产物与入口同目录 |
| `src/AEAssist4.JobPack.Machinist`（`acr/src/`） | 职业包 DLL | 机工的职业内容，手写事实；程序集 `MachinistAI.jobpack`，产物与入口同目录 |
| `src/AEAssist4.JobPack.WhiteMage`（`acr/src/`） | 职业包 DLL | 白魔法师的职业动作、量谱与真机读数；程序集 `WhiteMageAI.jobpack`，产物与入口同目录 |
| `src/AEAssist4.JobPack.Warrior`（`acr/src/`） | 职业包 DLL | 战士的职业动作、兽魂量谱与真机读数；程序集 `WarriorAI.jobpack`，产物与入口同目录 |
| `acr/tools/AEAssist4.JobFacts.Codegen`（`acr/tools/`） | 构建期生成 CLI | 把 `facts.json` 生成为 `Facts.g.cs`；`--verify` 做逐字节校验；只认 JSON，不引用业务程序集；与 Trainer 的 `facts-export` 同属 ACR 半边 |
| `test/AEAssist4.Simulation` | 类库 | 模拟战斗世界（零 Dalamud/Lumina 依赖）：模拟环境下唯一持有可变战斗状态的地方 |
| `test/AEAssist4.Simulator.Mocks` | 类库 | 独立纯库：假 Dalamud 服务、假 MemApi 适配器、`WorldGameObject` 与 `SimulatorEnvironment` |
| `test/AEAssist4.Simulator` | WinExe | 职业无关的离线模拟器（已清零诗人硬编码）：窗口壳与 `--combat-smoke` / `--headless-smoke` 验证，组合 Core、`Simulation` 与 `Simulator.Mocks` |
| `test/AEAssist4.CombatRoutine.Tests` | 测试 | 宿主侧契约、调度、生命周期、UI 与分析器单元测试（职业包场景在 `acr/test/`） |
| `test/AEAssist4.HostTestKit` | 类库 | 跨程序集公开的测试面：无头 harness 与夹具 |
| `test/AEAssist4.CombatRoutine.Benchmarks`（`acr/test/`） | Exe | 性能 profile |
| `test/AEAssist4.CombatRoutine.AcrTests`（`acr/test/`） | 测试 | ACR 侧契约、四个生产职业包与端到端验收 |
| `test/AEAssist4.CombatRoutine.Fidelity`（`acr/test/`） | 测试 | 事件级保真度：把日志动作重放进模拟世界、逐事件对账 |
| `tools/AEAssist4.BardAI.Trainer`（`acr/tools/`） | Exe | 诗人离线训练与评估 |
| `tools/AEAssist4.BardAI.Research`（`acr/tools/`） | 类库 | 从原规划内核剥离的离线研究搜索与截止期规划探索工具库，不随生产包发布 |
| `tools/AEAssist4.CombatRoutine.DataPipeline`（`acr/tools/`） | Exe | 数据管道：逐秒共识轴、队友 buff 分布、Dot 全局时钟复核 |
| `tools/AEAssist4.CombatRoutine.Training`（`acr/tools/`） | 类库 | 通用训练库：保真测量 / 对齐 / 认证与职业 profile（`FidelityProfile` 注入职业 id），以及 `Host/` 下的职业无关训练宿主（世界帧推进、执行宿主、episode 分区/轨迹/配对统计） |
| `tools/AEAssist4.Timeline.Validator`（`acr/tools/`） | Exe | 时间轴与 fight schedule 的离线合法性校验（委托共享 schema v3 `TimelineDocumentValidator`） |

职业内容不再是宿主工程：`src/AEAssist4.JobPack.Contracts/` 只放 ABI（接口、枚举、世界数据模型、`IJobSimulationHooks`、`JobPackRegistry`、`JobProbeLines`），事实与动作表住在 ACR 半边的 4 个职业包里（`Bard` / `Machinist` / `WhiteMage` / `Warrior`）。宿主不引用它们：`JobPackCatalog` 在运行期扫 `<ACR 根>/<目录名>/<目录名>.jobpack.dll`，按目录经独立可回收 `JobPackAssemblyLoadContext` 流式装载并注册进 `JobPackRegistry`，热重载或删除目录时彻底 `Unregister` 并卸载旧 ALC；框架层按 `JobId` / `JobGaugeKind` 查表（`src/AEAssist4/Framework/JobPack/JobPackCatalog.cs`）。契约文件由宿主提供，包以 `Private=false` 引用，类型身份靠共享工程唯一。原通用规划内核 `AEAssist4.CombatRoutine.Ai` 已下沉进 `AEAssist.ACR.BardAI`，离线研究检索部分剥离到 `acr/tools/AEAssist4.BardAI.Research`。模拟世界与测试引用 `JobPack.Contracts`，不引用 `acr/`。逐成员语义见 [contracts/job-pack-v1.md](contracts/job-pack-v1.md)。

`src/AEAssist4.CombatRoutine.Contracts/Timeline/` 里的四件东西共用一个程序集身份：`TimelineSchedule`（纯值）、`TimelineScheduleReader`（解析 schema 3 的 `schedule` 段）、`TimelineDocumentValidator`（schema v3 结构/字段/schedule 共享校验器）与 `CombatTimeline`（窗口 / 目标 / DoT 黑名单 / 爆发窗的通用查询基类）。因为它们就是 Contracts，包与宿主**本来就**共享同一份类型身份，不需要 `PackageAssemblyLoadContext` 里再登记一行；`BardTimeline : CombatTimeline` 只加 `NowMs(BardState)`。格式与校验见 [contracts/fight-schedule.md](contracts/fight-schedule.md)；离线自查用 ACR 半边的 `AEAssist4.Timeline.Validator`。

依赖方向：

- **Loader 不引用 Core**：运行时从 `<插件目录>/AEAssist4/AEAssist4.dll` 以流加载进可回收 `AssemblyLoadContext`；`CoreBridge.OnResolving` 优先复用 Default 上下文已加载的 Dalamud/Lumina/ImGui，保证跨 ALC 类型身份唯一；入口签名只用 Dalamud/BCL 类型。
- **Core 引用** Contracts（共享 ABI 类型身份）、JobPack.Contracts（职业包 ABI 与注册表）、ImGuiEx（ImGui 安全封装）、Analyzers（编译期）。
- **ACR 包只引用宿主工程**：`Contracts` 用 `ProjectReference`（`Private=false`，不复制宿主 DLL 进包目录），`AEAssist4.ACR.Common` 随包发布；抽仓时整批换成宿主编译产物。宿主把包当普通 ACR 包从 `Output/<配置>/ACR/{目录名}/{目录名}.dll` 加载（目录名=入口程序集名，如 `Output/<配置>/ACR/BardAI/BardAI.dll`）。
- **职业包引用宿主契约、不引用宿主实现**：4 个 `AEAssist4.JobPack.*` 工程只 `Private=false` 引用 `Contracts` 与 `JobPack.Contracts`，入口工程再 `Private=false` 引用自己的职业包工程（编译期可见，运行期不复制）。宿主与职业包之间没有编译期依赖，只有运行期的 `JobPackRegistry`：`JobPackCatalog` 经 `JobPackAssemblyLoadContext` 往表里写，框架层按 `JobId` / `JobGaugeKind` 读；入口 ALC 经 `JobPackCatalog.TryResolvePackAssembly` 按包目录复用同代次职业包程序集。
- **Simulator 引用 Core、`Simulation` 与 `Simulator.Mocks`**，走下面的离线接入路径。
- **Simulation 零 Dalamud 依赖**：`AEAssist4.Simulation` 只引用 Core、`CombatRoutine.Contracts` 与 `JobPack.Contracts`，不引用 Dalamud/Lumina；`IGameObject`/`ICharacter`/`IBattleChara`/`IPartyMember` 等 Dalamud 接口适配集中在纯库 `test/AEAssist4.Simulator.Mocks`。

### Core 内部的目录分工

- **顶层**：`App`（静态门面与唯一的每帧入口）、`CoreEntry`（两个 `Initialize` 重载的汇聚点）、`IDalamudHost` / `DalamudServiceHost`（宿主传入的 Dalamud 服务袋）、`Resources/`（随包资源）。
- **`Config/`**：`Configuration` 与它的 `CombatRoutine` 段、`UpdatePriorities`、i18n 文案（`loc/`）。
- **`Framework/`**：引擎层，15 个子目录——`Async/`、`Automation/`、`Di/`、`Diagnostics/`、`Extension/`、`JobPack/`、`Lifecycle/`、`Localization/`、`Log/`、`MemApi/`、`MemApiInterface/`、`Modules/`、`OnlineData/`、`Services/`、`Windows/`。`JobPack/` 含 `JobPackCatalog` 与可回收 `JobPackAssemblyLoadContext`；`OnlineData/` 是后台在线资源中心，统一下载并缓存 AoE 名单、死刑名单、无敌/不可读条状态四份表；`Windows/` 提供静态窗口与通用动态浮层接口 `IUiOverlayRenderer`。
- **`Modules/`**：业务模块（`Home/`、`CombatRoutine/`、`TargetSelector/`、`OnlineData/` 等）。目录不参与命名空间。
- **Framework 窗口层与模块解耦**：`Framework/Windows/` 不 `using` 模块命名空间；`RotationOverlayRenderer` 位于 `Modules/CombatRoutine/Ui/`，实现 `IUiOverlayRenderer` 并经容器 `IEnumerable<IUiOverlayRenderer>` 接入 `CoreEntry`。

## 三条接入路径

1. **线上**：Dalamud 加载 `AEAssist4.Loader` → `Plugin` 构造注入 Dalamud 服务 → `CoreBridge.Load()` 流式加载 Core 并反射 `CoreEntry.Initialize` → Core 用 `DalamudServiceHost` 组装 `IDalamudHost` → `ServiceRegistrar.Build(host)`。
2. **离线**：`AEAssist4.Simulator` 直接引用 Core，先把 `MockDalamudHost` 注册进 `IServiceCollection`，再调 `CoreEntry.Initialize(services, overrides)` → `ServiceRegistrar.Register(services)` + `SimulatorEnvironment.Apply` 按环境面清单替换实现 → `BuildServiceProvider`。Core 不改，跑在有内容的假数据上。
3. **ACR 包**：宿主不引用 ACR 工程，从 `Output/<配置>/ACR/{目录名}/{目录名}.dll` 以流读进独立可回收 ALC，校验声明后整目录原子发布。边界、加载与重载协议见 `ACR 架构图` 与 Contracts 的 `AGENTS.md`。

## DI 组合根

组合根只有 `src/AEAssist4/Framework/Di/ServiceRegistrar.cs`，两个入口：`Build(IDalamudHost)`（线上）与 `Register(IServiceCollection)`（离线，调用方可在 `Build` 之前覆盖注册）。ME.DI 只在 Core 内部使用，Loader 不碰容器。

`AddCore` 的顺序固定：Dalamud 单服务提取 → `[Service]` 服务与 MemApi 适配器 → 手工注册 → `Configuration` 工厂 → `[Module]` 模块。前两段与模块段由源生成器补 `partial` 钩子：

| 钩子 | 生成器 | 扫描依据 |
|---|---|---|
| `AddGeneratedDalamudServices` | `DalamudHostServiceGenerator` | `IDalamudHost` 的每个属性 |
| `AddGeneratedServices` | `ServiceRegistrationGenerator` | 每个 `[Service]` 类；实现 `IFrameworkUpdate` 的另补 `TryAddEnumerable(IFrameworkUpdate, 实现类)` |
| `AddGeneratedModules` | `ModuleStartupGenerator` | `[Module]` 标记的 `IModule` / `IModuleStartup` |

`IDalamudHost` 的 `UiBuilder` 由 `PluginInterface` 派生，其余服务按 `CoreBridge.EntrySignature` 的顺序传给 `DalamudServiceHost`。`IGameInteropProvider` 供启用AoE记录时监听原生动作效果。

手工注册只有三条：`Build` 里的 `services.AddSingleton(host)`、`ICombatRoutineService` 到已注册单例的映射，以及从宿主反序列化的 `Configuration`。每帧服务的 `IFrameworkUpdate` 映射由生成器补。

静态门面 `App` 持有 `IServiceProvider`（`Resolve<T>()` / `GetServices<T>()` / `Loc(key)`），服务 ImGui 热路径这类注入不进去的位置。

## 每帧管线

整个 Core 只有一个 `IFramework.Update` 订阅点，在 `App` 里；框架服务不自己订阅。启动时 `App` 把容器里所有 `IFrameworkUpdate` 按 `Priority` 排序缓存，之后每帧按序调用。优先级常量在 `Config/UpdatePriorities.cs`。

| 槽位 | 实现 | 每帧做什么 |
|---|---|---|
| 0 | `FrameworkDispatcher` | 排空“投递到框架线程”的队列；`Post` 不内联，排空点只有这里 |
| 1 | `TimerManager` | 检查最小堆里的到期定时器，在本帧内同步跑续体 |
| 3 | `MemApiAction` | 采集一次 `AnimationLock` 供共享；模拟环境下该槽被排除 |
| 5 | `CombatRoutineFrameCoordinator` | 战斗循环的唯一驱动入口：包侧观察 → `CombatRoutineService.ProcessFrame` |
| 6 | `ModuleManager` | 逐个模块调 `Update()`，单模块异常不冒泡 |
| 7 | `RotationOverlayRenderer` | 把拖动攒下的窗格位置节流落盘（≥500ms），不读帧、不选意图、不提交动作 |

槽位 2 与 4 是空槽，编号不复用。

目标选择器通过 `ICombatFrameTargetSelector` 接收同一份战斗帧，在时间轴和调度器之前更新已确认的硬目标。它有独立的设置和启用状态，见 [目标选择器](target-selector.md)。

一帧内的阶段顺序、窗口关闭/暂停/无当前 ACR 的旁路走向见 [单帧时序图](diagrams/combat-routine-frame.svg)；行为契约见 `openspec/specs/combat-routine-scheduling/spec.md`。

## 游戏数据访问层

分两层，边界是硬的：

- `Framework/MemApiInterface/` — `IMemApiXxx` 接口与纯值 DTO。业务代码只注入接口。
- `Framework/MemApi/` — 真实适配器，Core 里唯一允许直接访问 Dalamud 游戏数据/状态/内存结构的地方。

目录决定“谁能碰 Dalamud”：代码写在 `MemApi/` 里才碰得到 FFXIVClientStructs，`MemApiInterface/` 连 `unsafe` 都没有。接口决定“谁能被换掉”：生成器对非每帧服务发 `AddSingleton<IMemApiXxx, MemApiXxx>`，具体类型不进容器，所以 Simulator 换的是接口。接口签名不隔离 Dalamud，可以带 `IBattleChara`/`IGameObject`；给 ACR 作者的纯值面是 `CombatFrame`。

**环境面清单**：换一个环境必须提供的通道，包含且仅包含四类——读世界（`ICombatFrameSnapshotSource`）、动作机制（`IMemApiAction`）、帧外标量（`IMemApiAura` 的战斗/读图、`IMemApiClient` 的死亡）、时钟（`IClock`）。其余 `IMemApiXxx` 是“游戏能告诉你什么”，在模拟环境里由替身转发世界读数或报不可用。每个适配器在模拟环境里跑生产实现还是被替换，记在 `test/AEAssist4.Simulator/AGENTS.md` 的归属表，机械对应物是 `SimulatorEnvironment.cs` 的三张表。

## ACR 子系统

ACR 是仓库和发布流程控制的同进程受信任内部 DLL，不是外部分发格式或安全沙箱。宿主不做 manifest、hash、签名、capability 或程序集黑名单；正确性靠共享 Contracts 类型身份、声明一致性与固定容量校验，加上可回收 ALC 与统一 callback registry。

- **作者可见面 vs 宿主内部面**、ABI 边界：`src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`。包加载时通过 `CombatRoutineContractVersion`（`Current = 1`、`MinSupported = 1`）与 `CombatRoutinePackageAttribute.ContractVersion` 进行显式 ABI 版本握手，版本不兼容时直接拒绝加载。
- **加载 / 重载 / 卸载**：collectible ALC + 整目录原子提交 + break-before-make（先彻底关闭旧加载，再从磁盘读新 DLL；重载期间该目录没有 ACR 是预期）。顺序与失败回滚见 `src/AEAssist4/Modules/CombatRoutine/AGENTS.md`；行为契约见 `openspec/specs/combat-routine-rotation-loading/spec.md`。
- **宿主运行前提**（职业匹配、玩家存活、战斗/倒计时 gate）：见 [作者指南的“宿主运行前提”](combat-routine-package-authoring.md#update)。
- **容量、发布目录与发布门禁**：见 [容量与溢出策略](combat-routine-capacity-and-overflow.md) 与 [发布与客户端基线](combat-routine-release-baseline.md)。
- **外部时间轴 JSON**：见 [外部时间轴 JSON 格式](combat-routine-timeline-format.md)。
- **技能/状态名的中文译名**：见 [FF14 国服术语核对](ffxiv-cn-terminology-sources.md)。

## 设计原则

- **关注点分离**：Loader 纯反射，Core 管逻辑，ImGuiEx 管控件，Simulator 管模拟。
- **接口隔离**：游戏数据、状态和动作只经 `IMemApiXxx` 访问，直接碰 Dalamud / FFXIVClientStructs 的代码收敛在 `Framework/MemApi/`。
- **单一入口**：整个 Core 只有一个 `IFramework.Update` 订阅点，动作只从 CombatRoutine 的提交门出去。
- **可测试性**：同一份 Core 既跑在线上真实 MemApi 上，也跑在离线 Mock MemApi 上。
- **模拟环境只有一个状态所有者**：会随战斗变化的状态全部住在 `AEAssist4.Simulation` 的 `SimulatedCombatWorld`，时间由世界里的虚拟时钟显式推进，与渲染帧数无关；静态数据（技能词典、爆发药清单、图标）不进世界。
- **目录文档只覆盖重要节点**：规则见 [documentation.md](conventions/documentation.md)。

