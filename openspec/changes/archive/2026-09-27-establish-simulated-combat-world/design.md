## Context

模拟器现在有三层"假"，深度互不一致：

| 层 | 内容 | 深度 |
|---|---|---|
| Dalamud 服务 | `MockDalamudHost` 组装 19 个假服务 | 大多空壳（`MockObjectTable` 玩家恒 null、`MockPartyList` 空队伍、`MockDataManager` 查询抛、`MockJobGauges.Get<T>()` 抛） |
| MemApi 数据 | 5 个 `MockMemApi*` | 富数据，但是**编译期常量** |
| 帧与动作源 | `BardScenarioController` 同时实现 `ICombatFrameSnapshotSource` 与 `IMemApiAction` | 按 `Scenario` 枚举查表，时间冻结 |

真代码与假数据是混在一起的：覆盖回调只换 7 项（`SimulatorWindow.cs:91-98`），其余真实适配器（`MemApiAura`、`MemApiCombat`、`MemApiJobGauge`、`MemApiParty`、`MemApiChat`、`MemApiIcon`、`MemApiCountdown` 以及具体类型 `MemApiAction`）照常实例化，其中 `MemApiAction` 每帧都在 `MockFramework.TriggerFrame()` 下跑 `OnFrameworkUpdate`。所以"哪些是真的"这个问题今天没有单点答案。

时基有三处：`BardScenarioController._nowMs`（只跳 +100）、`Clock` 的 QPC（模拟器没替换它）、`MockFramework.LastUpdate` 的 `DateTime.Now`。

约束：

- `combat-routine-combat-snapshot` 要求发布路径稳态零分配、帧是纯值、容量固定。模拟世界的输出必须满足同一份契约。
- `combat-routine-package-demo` 已要求 fixture 确定性提供 gauge/statuses/cooldowns/charges/entities/party/encounter/event history。
- `AEAssist4.CombatRoutine.Tests.csproj:17` 已经引用 Simulator，`SimulatorBardScenarioTests` 就是靠它跑生产 scheduler 的——模拟 fixture 已经是两个宿主的共用件，只是没有自己的家。

## Goals / Non-Goals

**Goals:**

- 模拟环境下"战斗现在是什么样"只有一个持有者，替身只负责翻译与驱动。
- 时间由一处推进，帧内帧外同一个时基。
- 两个宿主（模拟器窗口、xUnit）用同一个世界、同一份场景数据。
- 线上路径零改动。

**Non-Goals:**

- 不实现动作后果（复唱起转、buff 挂上、掉血、目标死亡）——`simulate-action-consequences` 的范围。
- 不动真实性：假数据下沉到 Dalamud 服务层、假 `IBattleChara`、录制回放都不在这里。
- 不做非诗人量谱场景（沿用 `complete-job-gauge-payloads` 已记的理由）。
- 不把推进做成"跟着墙钟实时跑"。虚拟时钟的推进始终显式。

## Decisions

### 1. 接缝选在 MemApi，不往 Dalamud 服务层下沉

**选择**：世界实现 Core 的接口（`IClock`、`ICombatFrameSnapshotSource`、读世界的那几个 `IMemApiXxx` 的替身由模拟器侧提供）。

**理由**：Dalamud 服务层不是可用接缝，三条硬证据：

- 全仓**没有任何一个类实现 `IBattleChara`/`IGameObject`/`ICharacter`**。现有 Mock 全部是收下这些类型再忽略参数（`MockMemApiTarget.cs:21-40` 一律返回 `Vector3.UnitZ` 之类）。要往下沉，先得把这些只读门面一个个实现出来。
- `IDataManager` 后面是 Lumina 的 Excel sheet，需要游戏数据文件——**物理墙**。`MockDataManager` 抛异常不是懒，是没得选。
- `IJobGauges.Get<T>()` 的 `T` 是 Dalamud 不可构造的类型，`MockJobGauges.cs:11` 直接抛。

**备选与否决理由**：假 FFXIVClientStructs 内存（给游戏结构体分配一份镜像内存，让真实适配器照常读）——等于自己重写一遍游戏，且 struct 布局随客户端版本变，仓里最容易烂的 `MemApiCountdown.cs:39-46` 手写偏移就是先例。

### 2. 世界放独立工程 `test/AEAssist4.Simulation/`

**选择**：新纯库工程，模拟器与测试各加一条引用。

**理由**：世界已经有两个消费者（`AEAssist4.CombatRoutine.Tests.csproj:17` 引用 Simulator），放在 Simulator 里等于让"窗口应用"当世界的所有者，还会让世界顺手拿到 OpenTK/ImGui 的依赖——那正是"模拟逻辑依赖渲染"的开始。独立工程也给了它一份自己的 `AGENTS.md`（`module-documentation` 要求含源码目录在某处被描述到）。

**备选与代价**：放进 `AEAssist4.Simulator/Simulation/` 子目录——零 csproj 改动，但世界的依赖边界靠人守。另外 `docs/architecture.md:32` 的工程表与 `docs/framework-architecture.html` 的工程关系图都要多一个节点，这份文档成本独立工程就躲不掉，不作为选它的理由。

### 3. 虚拟时钟实现 `IClock`，不新加接口

**选择**：`VirtualClock : IClock`，在模拟器的覆盖回调里替换掉 `Clock`。

**理由**：`framework-monotonic-clock` 要求"全仓只有一个单调时钟"。另加一个 `ISimClock` 会让"现在几点"重新变成两个问题，而规格刚把这件事收口。替换单例之后，"帧时间戳从注入的 `IClock` 取基准"这条要求**不用改语义**，只是那个 `IClock` 换了个实现。

**AEAS0008 不受影响**：`VirtualClock` 一行取时间的 API 都没有（它被推进而不是去问时间），不需要进白名单；分析器也不覆盖 `test/`。

### 4. 状态放固定容量数组，按 span 回填

**选择**：世界的实体/队伍/状态/动作状态是预分配的定长数组，每帧按 `CombatFramePublisher` 声明的顺序抄进目标 `Span`。

**理由**：`combat-routine-combat-snapshot` 的"稳态零分配"是发布路径的硬约束，而候补实现很容易写成 `List<T>` 再拷（现有 10 个测试用替身就是这么写的）。世界是长期存活的那一份，一开始就按契约的形状写，后面才不用回头改。

### 5. 场景降级为 setup

**选择**：`BardSimulatorScenario` 保留，但它的语义从"选一份数据表"改成"给世界做一次 setup + 一次交互注入"。

**理由**：`docs/combat-routine-simulator-fixtures.md:31` 已经定了"新增场景时同时更新 controller/面板/smoke 遍历/测试"这条流程；把场景变成 setup 之后，流程不变，但新场景不必再编一堆常量——它改的是世界的一个初值。这也是"逐步模拟"能持续下去的前提：加深模拟的入口是世界的状态，不是场景的 switch。

### 6. 静态数据不进世界

**选择**：技能/物品名字典、爆发药清单、图标这些留原处（`MockMemApiData`/`MockMemApiTextures`）。

**理由**：判据是"会不会随战斗变化"。静态数据模拟它没有收益，进了世界只会让世界变成一个杂物间。

## Risks / Trade-offs

- **模拟时间与真实时间脱钩**（100ms/次推进 vs 60Hz 渲染）。这是特性不是缺陷——确定性验证要的就是这个。但 `--bard-smoke` 的验收口径要跟着改：从"渲染了 10 张图"变成"跑完了 10 段有时间的战斗"，"跑完"需要一个显式的推进预算。
- **现有 10 个场景的断言会动**。`SimulatorBardScenarioTests.cs:148-175` 现在直接断言 controller 的读数；改成对世界断言是机械改动，但 `MonotonicTimeMs > 10_000`（`:35`）这类初始值断言要重新定基准。
- **场景语义重写可能悄悄改掉某个场景的效果**。`SourceLoss` 的"整体报不可用"（`:140-173`）是最容易写坏的一处——它必须保持"来源失败"而不是"读到空集合"，这条在现有测试里有断言，重构后要逐条复核。
- **多一个工程 = 多一份文档义务**。`module-documentation` 要求新增目录在某处被描述到，`architecture-diagrams` 要求工程关系图同步——都记进 tasks。
