> 回答什么问题 / 读者 / 不回答什么：回答"职业内容外部化之后，宿主与职业包之间那份 ABI 长什么样"——包放在哪、宿主怎么装载、`IJobPack` / `IJobWorld` / `IJobClient` 的每个成员谁在消费、哪些状态不许跨帧、哪一步失败时宿主退到什么程度。读者是写职业包的人、改宿主职业接缝的人、排查"包在目录里但量谱/诊断行为空"的人。不回答诗人与机工的具体数值与选招策略（见 [brd-facts-v1.md](../../acr/docs/contracts/brd-facts-v1.md) 与 `acr/docs/ai-acr/`），也不回答 ACR 包的作者面、回调协议与规划内核（见 `docs/contracts/planner-v1.md`、`src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`）。

> 状态：**P3 冻结**。P0–P2 已经把两个职业的世界数据、量谱、事实与诊断行搬进职业包，宿主不再认识具体职业；本文件是那条边界在 P3 的现状快照，不是对未来的承诺。改 `IJobPack` / `IJobWorld` / `IJobClient` / `IJobGaugeSource` 的签名等于改 ABI：同一次改动必须带上两个包、`test/AEAssist4.HostTestKit/TestJobPack.cs` 与本文。

# 落点与身份

```text
src/AEAssist4.JobPack.Contracts/               ABI 工程（net10.0-windows，命名空间 AEAssist4.JobPack）
    └─ 只引用 CombatRoutine.Contracts 与 AEAS 分析器；不引 Core、不引 Simulation、不碰 Dalamud

acr/src/AEAssist4.JobPack.Bard/                诗人职业内容（程序集 BardAI.jobpack）
acr/src/AEAssist4.JobPack.Machinist/           机工职业内容（程序集 MachinistAI.jobpack）

Output/ACR/BardAI/BardAI.dll                   入口程序集（RotationManager 的装载链）
Output/ACR/BardAI/BardAI.jobpack.dll           职业内容（JobPackCatalog 的装载链）
```

两条装载链共用"目录名 = 入口程序集名"这条既成事实，靠**文件名后缀**分开：职业包的 dll 必须叫 `<包目录名>.jobpack.dll`（`src/AEAssist4/Framework/JobPack/JobPackCatalog.cs:22` 的 `Suffix`），入口仍叫 `<包目录名>.dll`。

- **不能改成短名**（`BardAI.dll`、`jobpack.dll`）：宿主扫描时按 `<目录名> + 后缀` 在目录里找，短名要么命中入口程序集、要么在别的包目录里撞名，症状是"包静默漏装"——扫描器不报错，只是找不到。
- **不能合并进入口 dll**：入口是 ACR 的装载单元，热重载会整目录换掉它；职业内容一旦绑在入口里，"只换内容不换入口"和"只换入口不换内容"都不可能。而且宿主在不装载入口的场合也要用包：模拟器只装职业包不装 ACR 包（`test/AEAssist4.Simulator/Program.cs:12`），量谱映射在框架层按 `JobId` 查注册表。单 DLL 与类型身份分叉的教训见 [planner-v1.md](planner-v1.md) 的「落点与身份」：跨包引用会让可回收 ALC 里的类型身份分叉，所以包只以 `Private=false` 引用宿主工程，运行期复用宿主那一份契约程序集。

宿主的装载动作只有两处：启动时一次（`src/AEAssist4/CoreEntry.cs:47`），以及每次 `RotationManager.ReloadAll` 成功后的一次重扫（`src/AEAssist4/Modules/CombatRoutine/Rotation/RotationManager.cs:124` 调 `JobPackCatalog.Refresh`）。扫描规则写在 `JobPackCatalog.RegisterFromDirectory`（`src/AEAssist4/Framework/JobPack/JobPackCatalog.cs:34`）：逐个直接子目录、大小写不敏感地找那个文件名、按字节流读进 `IJobPack` 所在的 ALC（`JobPackCatalog.cs:128`）、实例化每个实现 `IJobPack` 的非抽象类型、交给 `JobPackRegistry.Register`。

装载器**不认职业**：它不读职业 id、不校验 `Job` 与目录名是否匹配、不调包的任何方法。所以 `IJobPack` 是"按形状认出来"的契约，而不是宿主侧的一张职业表。

# IJobPack：一个包自报的六件事

`src/AEAssist4.JobPack.Contracts/JobPackContracts.cs:7`。

| 成员 | 语义 | 谁读它 |
|---|---|---|
| `Id`（`:10`） | 包的自述 id，字符串 | 宿主运行期不读：`JobPackCatalog` 只做 `is IJobPack` 判断，注册表按 `Job`/`GaugeKind` 建索引。它给包作者、日志与排查用 |
| `Job`（`:13`） | 这个包服务哪个 `JobId` | 注册表主键（`JobPackRegistry.cs:14`），`For(JobId)` 查它（`JobPackRegistry.cs:25`）；`JobGaugeMapping.cs:46` 与 `WorldProbe.cs:601` 按玩家职业取包 |
| `GaugeKind`（`:16`） | 这个包的量谱属于哪个 `JobGaugeKind` | 注册表次键（`JobPackRegistry.cs:14`），`ForGauge` 查它（`JobPackRegistry.cs:34`）；`PlayerStatsDebugStateProvider.cs:51`、`CombatFramePublisher.cs:77`、`TimelineConditionEvaluator.cs:225` 都按帧里的量谱种类查 |
| `FactsHash`（`:19`） | 职业事实内容的指纹（SHA-256，64 个十六进制字符） | **宿主运行期不校验**。消费者是保真门禁 `acr/test/AEAssist4.CombatRoutine.Fidelity/FactsReconciliationTests.cs:110` 与训练器的机制 profile（`acr/tools/AEAssist4.CombatRoutine.Training/Profiles/MechanicsProfileManifest.cs:95` 传入期望哈希，不匹配就抛） |
| `World`（`:22`） | 世界侧知识：动作表、量谱规则、时间口径 | `test/AEAssist4.Simulation` 的装配方、模拟器场景控制器（见下一节） |
| `Client`（`:25`） | 真机侧知识：读量谱、钳位上界、探针、时间轴字段、统计面板字段 | 框架层：`JobGaugeMapping.cs:46`、`WorldProbe.cs:613`、`PlayerStatsDebugStateProvider.cs:53`、`TimelineConditionEvaluator.cs:226`、`CombatFramePublisher.cs:348` |

`FactsHash` 的写法有两条既定事实来源：诗人是生成物（`acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs:34` 的常量），机工是手写常量加一个算哈希的静态方法（`acr/src/AEAssist4.JobPack.Machinist/MachinistJobFacts.cs:20` 与 `MachinistJobFacts.cs:175` 的 `ComputeFactsHash()`）。两边都走 SHA-256，工具的用法见 [brd-facts-v1.md](../../acr/docs/contracts/brd-facts-v1.md)。

# IJobWorld：世界侧的职业知识

`src/AEAssist4.JobPack.Contracts/IJobWorld.cs:7`。这张表里的东西**不参与真机运行**，只喂给模拟世界与保真门禁：宿主从不按包的动作表施法。

| 成员 | 语义 | 谁消费它 |
|---|---|---|
| `Actions`（`:10`） | 完整动作表（`SimulatedActionSpec`：种类、威力、复唱、动画锁、目标、条件、量谱后果） | 模拟器场景把它整表铺进世界（`test/AEAssist4.Simulator/DalamudMock/BardScenarioController.cs:208`） |
| `Potion`（`:13`） | 这个职业用哪瓶爆发药（可为 `null`） | 场景控制器挑药（`BardScenarioController.cs:64`、`:213`） |
| `Timing`（`:16`） | 世界的时间口径：GCD 复唱毫秒与复唱组、DoT 节拍、默认动画锁 | 模拟世界在 setup 阶段取一次（`test/AEAssist4.Simulation/SimulatedCombatWorld.Timing.cs:24` 的 `ResolveJobTiming`），之后热路径只读字段；没有包时回落中立默认（同文件 `:14`） |
| `GaugeRules`（`:19`） | 状态/事件驱动的量谱累积规则 | 场景整表声明（`BardScenarioController.cs:297`） |
| `DamageModifiers`（`:22`） / `RateModifiers`（`:25`） | 增伤与速率修正（条件 + 系数） | 同上（`BardScenarioController.cs:298`、`:299`） |
| `PotencyScalings`（`:28`） / `LinearPotencyScalings`（`:31`） / `HitScalings`（`:34`） | 威力按条件改写、按属性线性缩放、按条件改命中段数 | 同上（`BardScenarioController.cs:300`、`:301`、`:302`） |
| `CreateGaugeModel`（`:37`） | 造一份本职业的可变量谱模型（每个世界一份） | 世界建默认量谱（`test/AEAssist4.Simulation/SimulatedCombatWorld.Gauge.cs:41`） |
| `TryReadGaugeField`（`:43`） | 按字段身份读一份载荷里的读数 | 帧发布时的钳位诊断（`src/AEAssist4/Modules/CombatRoutine/Targeting/CombatFramePublisher.cs:356`）与模拟世界的读字段转发（`SimulatedCombatWorld.Gauge.cs:92`） |
| `ActionsForLevel`（`:46`） | 按等级过滤后的动作表 | 按等级跑的场景（`acr/test/AEAssist4.CombatRoutine.AcrTests/MachinistCombatRunTests.cs:549`） |
| `TryGetActionId`（`:49`） | 目录 key → 游戏动作 id | `--combat-run` 的动作键解析（`test/AEAssist4.Simulator/CombatRunCheck.cs:138`） |

一句话记住方向：`World` 是"模拟器与门禁用的世界数据"，`Client` 是"真机上从游戏内存读数的适配器"。把两者混在一起会立刻破掉"宿主不许引用 `acr/`"这条边界——世界数据在宿主侧的类型只能在 `test/AEAssist4.Simulation` 里出现。

# IJobClient：真机侧的职业知识

`src/AEAssist4.JobPack.Contracts/IJobClient.cs:7`（接口在 `:9` 起，两个记录在 `:25` 与 `:28`）。

| 成员 | 语义 | 谁消费它 |
|---|---|---|
| `TryReadGauge`（`:9`） | 从一个 `IJobGaugeSource`（宿主的 21 个 typed 原始读数）拼出本职业的 `JobGaugePayload` | 量谱映射的第一顺位（`src/AEAssist4/Framework/MemApi/JobGaugeMapping.cs:46`）；返回 `false` 才落到宿主的非包兜底 |
| `GaugeBounds`（`:12`） | 字段名 → 合理上界（`JobGaugeBound`） | 钳位诊断（`CombatFramePublisher.cs:348`）：读数越过上界只记一条 `GaugeAnomaly` 字段名，不拦帧 |
| `CreateProbeTracker`（`:15`） | 造一个探针记录器（每个探针一份） | `WorldProbe` 在包或量谱种类变化时换 tracker（`src/AEAssist4/Modules/CombatRoutine/Diagnostics/WorldProbe.cs:613`） |
| `TryReadTimelineField`（`:18`） | 按不透明字段名读一个时间轴条件要的 `long` | 时间轴的 `jobGauge` 条件（`src/AEAssist4/Modules/CombatRoutine/Timeline/TimelineConditionEvaluator.cs:226`） |
| `StatsDebugFields`（`:21`） | 统计面板要展示的字段（key + 从载荷取值的读法） | 玩家统计调试面板（`src/AEAssist4/Modules/CombatRoutine/Diagnostics/PlayerStatsDebugStateProvider.cs:53`） |

# 无状态要求

**包实例、`World`、`Client` 都是单例**：注册表里一个包只留一份（`JobPackRegistry.Register` 覆盖写），`World`/`Client` 每次被 `IJobPack` 的属性返回同一实例。因此这三者**不许有可变字段**。

跨帧状态只有两个合法落点：

| 落点 | 粒度 | 谁持有 | 例子 |
|---|---|---|---|
| `JobGaugeModel`（`src/AEAssist4.JobPack.Contracts/JobGaugeModel.cs:22`） | **每个世界一份**：`CreateGaugeModel` 每次造新的，`Clone` 也被世界在 fork 时用 | 模拟世界（`SimulatedCombatWorld.Gauge.cs:41`）；真机侧宿主不持有模型 | 诗人歌计时、诗心计数、DoT 节拍 |
| `IJobProbeTracker`（`src/AEAssist4.JobPack.Contracts/IJobProbeTracker.cs:11`） | **每个探针一份**：`CreateProbeTracker` 每个 `WorldProbe` 面各造一份 | 宿主诊断（`WorldProbe.cs:613`） | 诗人调试行里跨帧要保持的上一帧状态 |

违反后的症状是可复现的，不是理论风险：

- 状态放进 `World` 或 `Client` → 同一次测试里两个世界（`SimulatedCombatWorld` 的 fork、并行测试各自 `new` 一个世界）互相改对方的量谱，表现为"单跑绿、全量跑红"，且读数取决于测试执行顺序。
- 状态放进包实例 → ACR 重载后旧包实例被新包覆盖，旧实例上的残留状态与新入口的世界对不上；`WorldProbe` 环探针（`WorldProbe.cs:613` 会按包换 tracker）读到的是上一个职业的残留。
- 状态放进 `static` → 进程内所有会话共享，热重载与并行测试一起中招；这一条与 `src/AEAssist4.CombatRoutine.Contracts/AGENTS.md` 的"禁止 `static` 持有宿主服务"同源。
- 状态放进 `JobGaugeModel` 的 `static` 字段 → 看着像"每世界一份"，实际仍然是全局一份；`Clone` 出来的模型会共享它。世界的隔离断言在 `acr/test/AEAssist4.CombatRoutine.AcrTests/World/SimulatedGaugeEffectTests.cs`。

# 量谱方向

宿主只提供**原始读数**，不做职业解释：

```text
游戏内存 ──► IMemApiJobGauge : IJobGaugeSource   21 个 typed 属性（Paladin..Sage）原样可读
                        │
                        ▼
        IJobClient.TryReadGauge(source, out JobGaugePayload)   ← 职业包：选槽位、算派生值
                        │
                        ▼
                JobGaugePayload（一帧至多一个槽位非空）
```

- `IMemApiJobGauge` 只是 `IJobGaugeSource` 的宿主实现（`src/AEAssist4/Framework/MemApiInterface/IMemApiJobGauge.cs:14`）；21 个属性的声明全部在契约里（`src/AEAssist4.JobPack.Contracts/IJobGaugeSource.cs:12`）。它只放契约类型，不放 `HasPet` 这类宿主私有读数。
- **转成 `JobGaugePayload` 的知识在包里**：选哪个槽位、哪些字段是派生的、哪些读数为 0 时该报"没有量谱"，都是职业内容。诗人包在 `acr/src/AEAssist4.JobPack.Bard/BardJobClient.cs`，机工在 `MachinistJobClient.cs`。
- `JobGaugeMapping` 只给**非包职业**兜底：包优先（`JobGaugeMapping.cs:46`），包没有或拒读时落到 19 个非包职业的 switch。所以"宿主认识 19 个职业"是兜底现状，不是职业表。
- `PayloadSchemaVersion` 保持 1（`src/AEAssist4/Framework/MemApi/JobGaugeMapping.cs:21`）。职业包不给载荷加版本：槽位形状是契约的一部分，改形状等于改 `JobGaugePayload`，走契约变更流程而不是包内版本号。

# 诊断行与时间轴

## `WORLD` 行

`WORLD` 行只有**一个格式层**：`src/AEAssist4.JobPack.Contracts/JobProbeLines.cs:14`。宿主与职业包都用它拼 token，谁都不许自己拼字符串。

- 行首由 `JobProbeLines.Begin`（`JobProbeLines.cs:20`）写成 `WORLD <kind> | t=<ms>`；量谱段由 `AppendGauge`（`JobProbeLines.cs:90`）写，诗人口径是 `song/last/remain/soul/rep/codas`，没有量谱时写 `gauge=none`。
- 职业行由包里的 tracker 写：`acr/src/AEAssist4.JobPack.Bard/BardProbeTracker.cs:13`、`acr/src/AEAssist4.JobPack.Machinist/MachinistProbeTracker.cs:14`。宿主 `WorldProbe` 只负责组装上下文、调 `Observe`、把 `Append` 收到的整行交给日志（`src/AEAssist4/Modules/CombatRoutine/Diagnostics/WorldProbe.cs:621` 的 sink，`:630` 的 `EmitTrackerLine`）。
- **改一个 token 等于改脚本**：`WORLD` 行是训练器与外部脚本的输入格式，token 表是 `docs/world-probe.md` 里那张表。改 `JobProbeLines` 的 token、改 tracker 的字段顺序，同一次改动必须改那张表。

`JobProbeContext`（`src/AEAssist4.JobPack.Contracts/IJobProbeTracker.cs:42`）是宿主给 tracker 的只读快照：`NowMs`（`:45`）、`Gauge`（`:48`）、`HasGauge`（`:51`）、`Frame`（`:54`）、`Trigger`（`:57`）、`Verbose`（`:60`）、`Settings`（`:63`）、`Intent`（`:66`）、`ActualId`（`:69`）、`Success`（`:72`）、`Event`（`:75`）、`AnimationLockMs`（`:78`）。触发点由 `JobProbeTrigger`（`IJobProbeTracker.cs:26`）给出四种：`Frame`（每帧一条）、`Use`（动作提交后）、`Blocked`（被拦）、`Event`（世界事件）；上下文在 `WorldProbe.cs:581` 附近组装。

## 时间轴条件

时间轴里读职业量谱有两条写法，**新的写 `jobGauge`**：

| JSON | 解析结果 | 语义 |
|---|---|---|
| `{"type":"jobGauge","fact":"<字段名>","op":"AtLeast","value":1}` | `TimelineJobGaugeCondition`（`src/AEAssist4/Modules/CombatRoutine/Timeline/TimelineConditions.cs:158`） | `fact` 是不透明字段名，直接交给当前量谱种类对应的包去读（`TimelineConditionEvaluator.cs:226`）。没有包、载荷缺失或包读不到 → `Unknown` |
| `{"type":"bardGauge","fact":"SoulVoice","op":"AtLeast","value":80}` | `TimelineBardGaugeCondition`（解析在 `TimelineJsonReader.cs:151`） | **冻结的遗留别名**：`fact` 是五个枚举值之一，求值时映射到同一条职业量谱路径 |

解析器的注释把这条边界写死了：`jobGauge` 的字段不在宿主侧枚举化，"加一个职业不需要改宿主"（`src/AEAssist4/Modules/CombatRoutine/Timeline/TimelineJsonReader.cs:152`）。JSON 的完整 schema 见 [combat-routine-timeline-format.md](../combat-routine-timeline-format.md)。

# 时间口径（`JobWorldTiming`）

`src/AEAssist4.JobPack.Contracts/JobWorldTiming.cs:5` 有四个 `init` 属性：`GcdRecastMs`（`:8`，默认 2500）、`GcdRecastGroup`（`:11`，默认 57）、`DotTickMs`（`:14`，默认 3000）、`DefaultAnimationLockMs`（`:17`，默认 600）。默认值取职业中立常量，包只覆盖自己真正不同的项。

消费方只有一个：模拟世界。世界在 setup（`Reset` 与 `SetPlayer`）时按当前玩家的职业取一次（`test/AEAssist4.Simulation/SimulatedCombatWorld.Timing.cs:24`），把 GCD 时长、公共复唱组、DoT 节拍换成本地字段；之后 `Advance`、`Declare`、复唱就绪判定都读字段。没有包时用 `NeutralTiming`（同文件 `:14`），它等于 `JobWorldTiming` 的默认值。

`DefaultAnimationLockMs` 目前**没有消费者**：世界的动画锁完全由动作表里每个 `SimulatedActionSpec` 自己声明的 `AnimationLockMs` 决定（`src/AEAssist4.JobPack.Contracts/SimulatedActionSpec.cs` 的工厂给它默认值）。保留它是因为它是"这个职业的默认动画锁"这一条事实的落点；包若声明了却与动作表矛盾，以动作表为准。

# 加载、刷新与失败降级

宿主对包的态度是"**有就用，没有就按无量谱跑**"，逐项写清：

| 情形 | 宿主行为 |
|---|---|
| ACR 根目录不存在 | 返回 0，告警 `[JobPack] ACR directory not found, no job pack registered: <root>`（`JobPackCatalog.cs:38`），插件照常启动 |
| 目录里没有 `*.jobpack.dll` | 静默跳过这个目录，返回 0；不告警（这是"这个包只提供入口"的正常形态） |
| dll 里没有 `IJobPack` 实现 | 告警 `loaded but declares no IJobPack implementation (contract identity mismatch?)`（`JobPackCatalog.cs:72`）——最常见成因是契约程序集跨 ALC 出现两份 |
| dll 加载或构造抛异常 | 告警 `[JobPack] Failed to load job pack <path>: <类型>: <消息>`（`JobPackCatalog.cs:77`），只让这一个包缺席 |
| 版本不符（字段改名/字节换了但程序集身份没换） | 重扫时文件戳变了却仍拿回已加载的实例，告警 `changed on disk but <name> is already loaded in this session; restart to pick up the new bytes`（`JobPackCatalog.cs:116`）。**不会静默换成旧字节**，也不会假装新字节生效 |
| 重扫时同名 `JobId` 已有包 | last-wins 覆盖（`JobPackRegistry.cs:14`），不先清表——清表会留出一段"这个职业没有包"的空窗 |
| 没有包 | 该职业的 `JobGaugeMapping.TryBuild` 落到宿主兜底；量谱种类在时间轴里判 `Unknown`；`PlayerStatsDebugStateProvider` 没有额外字段；`WorldProbe` 不写职业诊断行；模拟世界里该职业没有动作表与量谱模型 |

热重载的语义边界要说清：`Refresh` 能处理"包目录增删"和"程序集身份变了"（版本号改了），**换不掉同名同版本的原地重编**——同一个 ALC 里同一程序集身份只装一次，第二次 `LoadFromStream` 返回已加载的那个实例（`test/AEAssist4.CombatRoutine.Tests/Contracts/JobPackCatalogTests.cs` 钉住这条：文件戳变了必须留告警）。要让新字节生效，只能重启会话或改 `AssemblyVersion`。

# 新增一个职业要改什么

**只加包**的那条路：

1. 新建 `acr/src/AEAssist4.JobPack.<Job>/`，`AssemblyName` 写 `<包目录名>.jobpack`、`OutputPath` 落到 `$(AcrOutputDir)<包目录名>\`（照 `acr/src/AEAssist4.JobPack.Bard/AEAssist4.JobPack.Bard.csproj:11` 与 `:12`）。
2. 实现 `IJobWorld` / `IJobClient` / `IJobPack`，事实来源用 `facts.json` + `tools/AEAssist4.JobFacts.Codegen`（默认输出路径见 `tools/AEAssist4.JobFacts.Codegen/FactsCodegen.cs:12`）。
3. 有量谱就实现 `JobGaugeModel` 与 `BardProbeTracker` 那一层的 tracker（照 `BardProbeTracker.cs:13`）。
4. 遍历目录的装载不需要任何注册代码：文件名对了就会被 `JobPackCatalog` 认出来。

**当前仍然要改宿主本体的地方**（诚实清单，别信"零改动"）：

| 改哪里 | 什么时候必须改 |
|---|---|
| `JobGaugeKind` 加一个槽位（`src/AEAssist4.CombatRoutine.Contracts/CombatFrame/JobGauge/`） | 游戏新职业在契约里还没有量谱种类；21 个现役职业不需要 |
| `IJobGaugeSource` 加一条 typed 属性（`src/AEAssist4.JobPack.Contracts/IJobGaugeSource.cs`） | 新职业的**内存布局/读数形状**与已有 21 个都不同；这是 Core 侧唯一碰游戏结构的落点 |
| `JobGaugePayload` 加具名 `init` 槽位 | 同上：载荷里没有能装这个职业读数的槽位 |
| `JobGaugeMapping` 的非包兜底（`src/AEAssist4/Framework/MemApi/JobGaugeMapping.cs:46` 之后的 switch） | 想在没有职业包时也读得出量谱。有包时不需要改 |
| `SimulatedActionSpec` 的动作词汇（新操作种类，而不是新字段） | 需要世界做一种它现在不会做的量谱操作；新字段不需要 |
| `JobWorldTiming` 的字段 | 上面四个数不够描述这个职业的时间口径 |

# 契约稳定性

`src/AEAssist4.JobPack.Contracts/` **没有 ABI 版本号，也没有公开面快照**：`test/AEAssist4.CombatRoutine.Tests/ContractsSurface.txt` 只钉 `AEAssist4.CombatRoutine.Contracts`，`JobPack.Contracts` 不在快照里。这条与 `src/AEAssist4.CombatRoutine.Contracts/AGENTS.md` 的口径一致——契约不靠版本号，靠三件事：

1. **共享源码 + 编译期**：宿主与两个包引用同一个工程，签名对不上就编译不过；包以 `Private=false` 引用，运行期复用宿主那份程序集，类型身份唯一。
2. **同一份格式层**：`JobProbeLines` 与 `JobProbeContext` 在契约里，宿主与包不可能各自写出两套 token。
3. **跨包一致性门禁**：`acr/test/AEAssist4.CombatRoutine.Fidelity/FactsReconciliationTests.cs:110` 要求每个包对外的 `FactsHash` 等于它自己事实内容算出来的值；`Contracts/JobPackRegistryTests.cs` 与 `Contracts/JobPackCatalogTests.cs` 钉注册与重扫语义。

代价是明确的：改 `IJobWorld`/`IJobClient` 的成员是**破坏性变更**，没有版本协商，两个包与 `test/AEAssist4.HostTestKit/TestJobPack.cs` 必须同批改。

# 验证

```powershell
dotnet build AEAssist4.sln -c Debug -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~JobPack|FullyQualifiedName~JobGaugeMapping"
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run
```

`--ai-run` 是端到端那条：它从 `Output/ACR/` 装职业包、用包的世界数据铺模拟环境、按诗人跑道跑六个阶段。读数变化要么是策略变了，要么是包的世界的数字变了，两者都得能解释。
