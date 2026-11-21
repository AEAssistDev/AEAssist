> 回答什么问题 / 读者 / 不回答什么：回答"职业内容外部化之后，宿主与职业包之间那份 ABI 长什么样"——包放在哪、宿主怎么装载、`IJobPack` / `IJobWorld` / `IJobClient` 的每个成员谁在消费、哪些状态不许跨帧、哪一步失败时宿主退到什么程度。读者是写职业包的人、改宿主职业接缝的人、排查"包在目录里但量谱/诊断行为空"的人。不回答诗人与机工的具体数值与选招策略（见 [brd-facts-v1.md](../../acr/docs/contracts/brd-facts-v1.md) 与 `acr/docs/ai-acr/`），也不回答 ACR 包的作者面、回调协议与规划内核（见 `docs/contracts/planner-v1.md`、`src/AEAssist4.CombatRoutine.Contracts/AGENTS.md`）。

> 状态：**P3 冻结，P4 修订，P5 收尾**。P0–P2 已经把两个职业的世界数据、量谱、事实与诊断行搬进职业包，宿主不再认识具体职业；P4 修掉独立审查报的阻断项（包程序集在进程里两份且 dll 被锁、单目录热重载不重扫包、非诗人 `gauge` 行消失、`test/AEAssist4.Simulation` 写死诗人、ABI 面没有快照），并把诗人专属的 `WORLD` 行 token 从 ABI 搬回包里的 `BardProbeLines`，再给 `JobPack.Contracts` 补了公开面基线；P5 修掉终审报的两条阻断（`SetPlayer` 换职业不重建量谱模型、合成包自报种类与模型不一致且注册表不复位），并把「已知例外」补成现实。本文件是那条边界在 P5 的现状快照，不是对未来的承诺。改 `IJobPack` / `IJobWorld` / `IJobClient` / `IJobGaugeSource` 的签名等于改 ABI：同一次改动必须带上两个包、`test/AEAssist4.HostTestKit/TestJobPack.cs`、`test/AEAssist4.CombatRoutine.Tests/JobPackContractsSurface.txt` 与本文。

# 落点与身份

```text
src/AEAssist4.JobPack.Contracts/               ABI 工程（net10.0-windows，命名空间 AEAssist4.JobPack）
    └─ 只引用 CombatRoutine.Contracts 与 AEAS 分析器；不引 Core、不引 Simulation、不碰 Dalamud

acr/src/AEAssist4.JobPack.Bard/                诗人职业内容（程序集 BardAI.jobpack）
acr/src/AEAssist4.JobPack.Machinist/           机工职业内容（程序集 MachinistAI.jobpack）

Output/<配置>/ACR/BardAI/BardAI.dll              入口程序集（RotationManager 的装载链）
Output/<配置>/ACR/BardAI/BardAI.jobpack.dll      职业内容（JobPackCatalog 的装载链）
```

两条装载链共用"目录名 = 入口程序集名"这条既成事实，靠**文件名后缀**分开：职业包的 dll 必须叫 `<包目录名>.jobpack.dll`（`src/AEAssist4/Framework/JobPack/JobPackCatalog.cs:24` 的 `Suffix`），入口仍叫 `<包目录名>.dll`。

- **不能改成短名**（`BardAI.dll`、`jobpack.dll`）：宿主扫描时按 `<目录名> + 后缀` 在目录里找，短名要么命中入口程序集、要么在别的包目录里撞名，症状是"包静默漏装"——扫描器不报错，只是找不到。
- **不能合并进入口 dll**：入口是 ACR 的装载单元，热重载会整目录换掉它；职业内容一旦绑在入口里，"只换内容不换入口"和"只换入口不换内容"都不可能。而且宿主在不装载入口的场合也要用包：模拟器只装职业包不装 ACR 包（`test/AEAssist4.Simulator/Program.cs:12`），量谱映射在框架层按 `JobId` 查注册表。单 DLL 与类型身份分叉的教训见 [planner-v1.md](planner-v1.md) 的「落点与身份」：跨包引用会让可回收 ALC 里的类型身份分叉，所以包只以 `Private=false` 引用宿主工程，运行期复用宿主那一份契约程序集。

宿主的装载动作有三处：启动时一次（`src/AEAssist4/CoreEntry.cs:47`）、每次 `RotationManager.ReloadAll`（`src/AEAssist4/Modules/CombatRoutine/Rotation/RotationManager.cs:126` 在重建会话**之前**调 `JobPackCatalog.Refresh`），以及 UI 那个"重载这一个包"按钮走的 `RotationManager.Reload(folderName)`（同文件 `:164` 也先刷包——只换入口不重扫包会留下"新入口 + 旧包"的错配）。扫描规则写在 `JobPackCatalog.RegisterFromDirectory`（`src/AEAssist4/Framework/JobPack/JobPackCatalog.cs:36`）：逐个直接子目录、大小写不敏感地找那个文件名、按字节流读进 `IJobPack` 所在的 ALC（`JobPackCatalog.cs:159` 的 `LoadPack`，用 `LoadFromStream`，**不锁 dll**——ACR 下一次构建要能覆写它）、实例化每个实现 `IJobPack` 的非抽象类型、交给 `TryRegister`（`JobPackCatalog.cs:119`）。`TryRegister` 只做两件事：**校验包自报的 `GaugeKind` 与它造的模型一致**（不一致就告警并让它缺席——见下面「装载期就拦」），然后交给 `JobPackRegistry.Register`。装完立刻把程序集登记进入口 ALC 的共享表（`JobPackCatalog.cs:61` 调 `PackageAssemblyLoadContext.AddHostAssembly`）：入口包对同名包程序集的引用命中共享表，复用宿主这一份，不会在包目录里再装第二份、也不会把 dll 按路径锁住。成功注册时打一条 `[JobPack] loaded <Id> (<文件>) job=<Job> gauge=<GaugeKind>`（`JobPackCatalog.cs:129`），排查"目录里是哪个包"就看它。

**装载期就拦的那一条（`GaugeKind` 自洽）**：`JobPackRegistry.Register` 会按 `Job` 与 `GaugeKind` 各写一把键，包如果自称诗人、造出来的却是僧量谱，那"诗人"这把键就指向僧模型，另一个职业的 `ForGauge` 被静默换人回答。所以 `JobPackCatalog.TryRegister` 会调一次 `pack.World.CreateGaugeModel()`，种类不匹配就告警 `<文件> declares gauge=X but its world builds Y models; skipped` 并且不注册。这是装载器**唯一**会调包方法的地方。

**热重载只处理"加"和"换"，不处理"删"**：同 ALC 同身份的程序集只装一次，重扫换不掉"同名同版本原地重编"（会告警 `changed on disk … restart to pick up the new bytes`）；删掉或改名一个包目录也不会注销——注册表没有按 `JobId` 摘除的入口（`Clear` 是整表清空，只给测试）。删包等于改部署，要重启。

装载器**不认职业**：它不读职业 id、不校验 `Job` 与目录名是否匹配、不用 `FactsHash`、不读包内配置。所以 `IJobPack` 是"按形状认出来"的契约，而不是宿主侧的一张职业表。

# IJobPack：一个包自报的六件事

`src/AEAssist4.JobPack.Contracts/JobPackContracts.cs:7`。

| 成员 | 语义 | 谁读它 |
|---|---|---|
| `Id`（`:10`） | 包的自述 id，字符串 | 宿主运行期读一处：`JobPackCatalog` 的成功日志（`loaded <Id> (<文件>)`，`JobPackCatalog.cs:71`）。注册表按 `Job`/`GaugeKind` 建索引，不用它；它给包作者、日志与排查用 |
| `Job`（`:13`） | 这个包服务哪个 `JobId` | 注册表主键（`JobPackRegistry.cs:14`），`For(JobId)` 查它（`JobPackRegistry.cs:25`）；`JobGaugeMapping.cs:46` 与 `WorldProbe.cs:610` 按玩家职业取包 |
| `GaugeKind`（`:16`） | 这个包的量谱属于哪个 `JobGaugeKind` | 注册表次键（`JobPackRegistry.cs:14`），`ForGauge` 查它（`JobPackRegistry.cs:34`）；`PlayerStatsDebugStateProvider.cs:51`、`CombatFramePublisher.cs:77`、`TimelineConditionEvaluator.cs:225` 都按帧里的量谱种类查 |
| `FactsHash`（`:19`） | 职业事实内容的指纹（SHA-256，64 个十六进制字符） | **宿主运行期不校验**。消费者是保真门禁 `acr/test/AEAssist4.CombatRoutine.Fidelity/FactsReconciliationTests.cs:110` 与训练器的机制 profile（`acr/tools/AEAssist4.CombatRoutine.Training/Profiles/MechanicsProfileManifest.cs:95` 传入期望哈希，不匹配就抛） |
| `World`（`:22`） | 世界侧知识：动作表、量谱规则、时间口径 | `test/AEAssist4.Simulation` 的装配方、模拟器场景控制器（见下一节） |
| `Client`（`:25`） | 真机侧知识：读量谱、钳位上界、探针、时间轴字段、统计面板字段 | 框架层：`JobGaugeMapping.cs:46`、`WorldProbe.cs:622`、`PlayerStatsDebugStateProvider.cs:53`、`TimelineConditionEvaluator.cs:226`、`CombatFramePublisher.cs:348` |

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
| `CreateGaugeModel`（`:37`） | 造一份本职业的可变量谱模型（每个世界一份） | 世界建默认量谱（`test/AEAssist4.Simulation/SimulatedCombatWorld.Gauge.cs:46`，按**当前玩家的 `JobId`** 查包；无包时为空模型） |
| `TryReadGaugeField`（`:43`） | 按字段身份读一份载荷里的读数 | 帧发布时的钳位诊断（`src/AEAssist4/Modules/CombatRoutine/Targeting/CombatFramePublisher.cs:356`）与模拟世界的读字段转发（`SimulatedCombatWorld.Gauge.cs:87` 的公开读口） |
| `ActionsForLevel`（`:46`） | 按等级过滤后的动作表 | 按等级跑的场景（`acr/test/AEAssist4.CombatRoutine.AcrTests/MachinistCombatRunTests.cs:549`） |
| `TryGetActionId`（`:49`） | 目录 key → 游戏动作 id | `--combat-run` 的动作键解析（`test/AEAssist4.Simulator/CombatRunCheck.cs:138`） |

一句话记住方向：`World` 是"模拟器与门禁用的世界数据"，`Client` 是"真机上从游戏内存读数的适配器"。把两者混在一起会立刻破掉"宿主不许引用 `acr/`"这条边界——世界数据在宿主侧的类型只能在 `test/AEAssist4.Simulation` 里出现。

# IJobClient：真机侧的职业知识

`src/AEAssist4.JobPack.Contracts/IJobClient.cs:7`（接口在 `:9` 起，两个记录在 `:25` 与 `:28`）。

| 成员 | 语义 | 谁消费它 |
|---|---|---|
| `TryReadGauge`（`:9`） | 从一个 `IJobGaugeSource`（宿主的 21 个 typed 原始读数）拼出本职业的 `JobGaugePayload` | 量谱映射的第一顺位（`src/AEAssist4/Framework/MemApi/JobGaugeMapping.cs:46`）；返回 `false` 才落到宿主的非包兜底 |
| `GaugeBounds`（`:12`） | 字段名 → 合理上界（`JobGaugeBound`） | 钳位诊断（`CombatFramePublisher.cs:348`）：读数越过上界只记一条 `GaugeAnomaly` 字段名，不拦帧 |
| `CreateProbeTracker`（`:15`） | 造一个探针记录器（每个探针一份） | `WorldProbe` 在包或量谱种类变化时换 tracker（`src/AEAssist4/Modules/CombatRoutine/Diagnostics/WorldProbe.cs:622`） |
| `TryReadTimelineField`（`:18`） | 按不透明字段名读一个时间轴条件要的 `long` | 时间轴的 `jobGauge` 条件（`src/AEAssist4/Modules/CombatRoutine/Timeline/TimelineConditionEvaluator.cs:226`） |
| `StatsDebugFields`（`:21`） | 统计面板要展示的字段（key + 从载荷取值的读法） | 玩家统计调试面板（`src/AEAssist4/Modules/CombatRoutine/Diagnostics/PlayerStatsDebugStateProvider.cs:53`） |

# 无状态要求

**包实例、`World`、`Client` 都是单例**：注册表里一个包只留一份（`JobPackRegistry.Register` 覆盖写），`World`/`Client` 每次被 `IJobPack` 的属性返回同一实例。因此这三者**不许有可变字段**。

跨帧状态只有两个合法落点：

| 落点 | 粒度 | 谁持有 | 例子 |
|---|---|---|---|
| `JobGaugeModel`（`src/AEAssist4.JobPack.Contracts/JobGaugeModel.cs:22`） | **每个世界一份**：`CreateGaugeModel` 每次造新的，`Clone` 也被世界在 fork 时用 | 模拟世界（`SimulatedCombatWorld.Gauge.cs:46`）；真机侧宿主不持有模型 | 诗人歌计时、诗心计数、DoT 节拍 |
| `IJobProbeTracker`（`src/AEAssist4.JobPack.Contracts/IJobProbeTracker.cs:11`） | **每个探针一份**：`CreateProbeTracker` 每个 `WorldProbe` 面各造一份 | 宿主诊断（`WorldProbe.cs:622`） | 诗人调试行里跨帧要保持的上一帧状态 |

违反后的症状是可复现的，不是理论风险：

- 状态放进 `World` 或 `Client` → 同一次测试里两个世界（`SimulatedCombatWorld` 的 fork、并行测试各自 `new` 一个世界）互相改对方的量谱，表现为"单跑绿、全量跑红"，且读数取决于测试执行顺序。
- 状态放进包实例 → ACR 重载后旧包实例被新包覆盖，旧实例上的残留状态与新入口的世界对不上；`WorldProbe` 环探针（`WorldProbe.cs:622` 会按包换 tracker）读到的是上一个职业的残留。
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

`WORLD` 行的**骨架只有一份**：`src/AEAssist4.JobPack.Contracts/JobProbeLines.cs:18` 里的职业中立原语（行首、`Field`/`Tri`/`Window`、`AppendStatuses`/`AppendActionState`/`AppendCharges`、只写种类的 `AppendGauge`）。宿主与职业包都用它拼骨架，谁都不许自己发明分隔符。职业段的字段名归职业包：诗人的 `songProc`/`muse`/`link` token 在 `acr/src/AEAssist4.JobPack.Bard/BardProbeLines.cs`，`gauge` 字段段在 `BardProbeTracker.EmitGauge`；契约里**不再出现任何诗人字段名**（P4 从 `JobProbeLines` 搬走）。

- 行首由 `JobProbeLines.Begin`（`JobProbeLines.cs:24`）写成 `WORLD <kind> | t=<ms>`。
- `gauge` 行**分两段**，界线是"职业知识归包、种类归宿主"：
  - 种类那一段归宿主：`JobProbeLines.AppendGauge`（`JobProbeLines.cs:97`）只写 `gauge=<Kind>`（没有载荷时 `gauge=none`），**不认识任何职业字段**。
  - `WorldProbe` 在**首帧或 `JobGaugeKind` 变化**时用 `WorldProbeLines.Begin`/`AppendGauge`/`Emit` 打一行仅含种类的 `gauge`（`src/AEAssist4/Modules/CombatRoutine/Diagnostics/WorldProbe.cs:631` 的 `EmitGaugeKindLine`）。包缺席时也照打——这是 P2 之前的行为，P2 一度把它丢给包 tracker，机工的 `default: return` 让非诗人整行消失。
  - 职业字段那一段归包：诗人的 `song/last/remain/soul/rep/codas` 由 `BardProbeTracker.EmitGauge`（`acr/src/AEAssist4.JobPack.Bard/BardProbeTracker.cs:141`）在种类之后追加。
  - 同一帧只有一行：tracker 先写了 `gauge` 通道，宿主就不再补（`WorldProbe.cs:640` 看 `_trackerEmittedGauge`，`WorldProbe.cs:659` 由 sink 置位）。诗人因此逐字保持原样，非诗人拿到"首帧 + 每次换种类"各一行。
- 职业行由包里的 tracker 写：`acr/src/AEAssist4.JobPack.Bard/BardProbeTracker.cs:14`、`acr/src/AEAssist4.JobPack.Machinist/MachinistProbeTracker.cs:14`。宿主 `WorldProbe` 只负责组装上下文、调 `Observe`、把 `Append` 收到的整行交给日志（`WorldProbe.cs:664` 的 `EmitTrackerLine`）。
- **改一个 token 等于改脚本**：`WORLD` 行是训练器与外部脚本的输入格式，token 表是 `docs/world-probe.md` 里那张表。改 `JobProbeLines` 的 token、改 tracker 的字段顺序，同一次改动必须改那张表。

`JobProbeContext`（`src/AEAssist4.JobPack.Contracts/IJobProbeTracker.cs:42`）是宿主给 tracker 的只读快照：`NowMs`（`:45`）、`Gauge`（`:48`）、`HasGauge`（`:51`）、`Frame`（`:54`）、`Trigger`（`:57`）、`Verbose`（`:60`）、`Settings`（`:63`）、`Intent`（`:66`）、`ActualId`（`:69`）、`Success`（`:72`）、`Event`（`:75`）、`AnimationLockMs`（`:78`）。触发点由 `JobProbeTrigger`（`IJobProbeTracker.cs:26`）给出四种：`Frame`（每帧一条）、`Use`（动作提交后）、`Blocked`（被拦）、`Event`（世界事件）；上下文在 `WorldProbe.cs:590` 附近组装。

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
| ACR 根目录不存在 | 返回 0，告警 `[JobPack] ACR directory not found, no job pack registered: <root>`（`JobPackCatalog.cs:40`），插件照常启动 |
| 目录里没有 `*.jobpack.dll` | 静默跳过这个目录，返回 0；不告警（这是"这个包只提供入口"的正常形态） |
| dll 里没有 `IJobPack` 实现 | 告警 `loaded but declares no IJobPack implementation (contract identity mismatch?)`（`JobPackCatalog.cs:79`）——最常见成因是契约程序集跨 ALC 出现两份 |
| dll 加载或构造抛异常 | 告警 `[JobPack] Failed to load job pack <path>: <类型>: <消息>`（`JobPackCatalog.cs:84`），只让这一个包缺席 |
| 版本不符（字段改名/字节换了但程序集身份没换） | 重扫时文件戳变了却仍拿回已加载的实例，告警 `changed on disk but <name> is already loaded in this session; restart to pick up the new bytes`（`JobPackCatalog.cs:123`）。**不会静默换成旧字节**，也不会假装新字节生效 |
| 重扫时同名 `JobId` 已有包 | last-wins 覆盖（`JobPackRegistry.cs:14`），不先清表——清表会留出一段"这个职业没有包"的空窗 |
| 没有包 | 该职业的 `JobGaugeMapping.TryBuild` 落到宿主兜底；量谱种类在时间轴里判 `Unknown`；`PlayerStatsDebugStateProvider` 没有额外字段；`WorldProbe` 仍写一行仅含种类的 `gauge`（首帧/换种类，`WorldProbe.cs:631`），不写包 tracker 的那些职业行；模拟世界里该职业没有动作表，量谱模型为空 |

热重载的语义边界要说清：`Refresh` 能处理"包目录增删"和"程序集身份变了"（版本号改了），**换不掉同名同版本的原地重编**——同一个 ALC 里同一程序集身份只装一次，第二次 `LoadFromStream` 返回已加载的那个实例（`test/AEAssist4.CombatRoutine.Tests/Contracts/JobPackCatalogTests.cs` 钉住这条：文件戳变了必须留告警）。要让新字节生效，只能重启会话或改 `AssemblyVersion`。

装载**不留文件句柄**：包 dll 走 `LoadFromStream`，且装完登记进共享表，入口 ALC 不会再用 `LoadFromAssemblyPath` 装第二份。两条测试钉这个前提：`acr/test/AEAssist4.CombatRoutine.AcrTests/Lifecycle/PackageSessionTests.cs` 的 `EntryContextReusesTheCatalogJobPackAssemblyAndKeepsTheDllUnlocked`（装完对包 dll 做 `FileAccess.ReadWrite` + `FileShare.None` 打开，并在入口 ALC 里解析 `BardAI.jobpack` 时拿到宿主那一份实例），以及同一文件的 `TestPackage.InstallInto` 现在**无条件覆写**旧文件（同进程反复铺同一份包不再撞 `being used by another process`）。

# 新增一个职业要改什么

**只加包**的那条路：

1. 新建 `acr/src/AEAssist4.JobPack.<Job>/`，`AssemblyName` 写 `<包目录名>.jobpack`、`OutputPath` 落到 `$(AcrOutputDir)<包目录名>\`（照 `acr/src/AEAssist4.JobPack.Bard/AEAssist4.JobPack.Bard.csproj:11` 与 `:12`）。
2. 实现 `IJobWorld` / `IJobClient` / `IJobPack`，事实来源用 `facts.json` + `acr/tools/AEAssist4.JobFacts.Codegen`（默认输出路径见 `acr/tools/AEAssist4.JobFacts.Codegen/FactsCodegen.cs:18`）。
3. 有量谱就实现 `JobGaugeModel` 与 `BardProbeTracker` 那一层的 tracker（照 `BardProbeTracker.cs:14`）。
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

`src/AEAssist4.JobPack.Contracts/` **有公开面快照，仍然没有 ABI 版本号**：`test/AEAssist4.CombatRoutine.Tests/JobPackContractsSurface.txt` 是它的反射快照，由 `Contracts/JobPackContractsSurfaceTests.cs` 钉住——与 `ContractsSurface.txt` 钉 `AEAssist4.CombatRoutine.Contracts` 是同一套做法、同一个工程、同一种 `-explicit` 重生成入口（命令写在 `test/AEAssist4.CombatRoutine.Tests/AGENTS.md` 的「重生成契约面基线」）。快照管"公开面有没有变"（类型、成员、签名、常量值），不管语义；语义还是靠下面三件事：

1. **共享源码 + 编译期**：宿主与两个包引用同一个工程，签名对不上就编译不过；包以 `Private=false` 引用，运行期复用宿主那份程序集，类型身份唯一。
2. **同一份骨架**：`JobProbeLines` 与 `JobProbeContext` 在契约里，宿主与包不可能各自发明一套分隔符与行首；`JobProbeLines` 只放职业中立的原语，职业段（字段名、来源标签、行内顺序）归包——诗人在 `BardProbeLines` + `BardProbeTracker.EmitGauge`。所以"加一条职业诊断行"不需要改 ABI，只有"改行首/改未知值的写法"才要。
3. **跨包一致性门禁**：`acr/test/AEAssist4.CombatRoutine.Fidelity/FactsReconciliationTests.cs:110` 要求每个包对外的 `FactsHash` 等于它自己事实内容算出来的值；`Contracts/JobPackRegistryTests.cs` 与 `Contracts/JobPackCatalogTests.cs` 钉注册与重扫语义。

代价是明确的：改 `IJobWorld`/`IJobClient` 的成员是**破坏性变更**，没有版本协商，两个包、`test/AEAssist4.HostTestKit/TestJobPack.cs` 与那份快照必须同批改。快照的作用是先把差异摆出来——"只改一边"会在普通测试里立刻红，而不是等到运行期才发现包与宿主对不上。

`JobPackRegistry.All` 已删：全仓（含测试）除定义外零消费者。枚举"注册表里现在有哪些包"不是 ABI 要保证的能力——注册表是 last-wins 的查询索引，不是清单；包在不在看目录与 `[JobPack] loaded` 日志，真要列就从磁盘扫。

# 已知例外

这条边界上还剩七处"宿主或 Simulation 侧仍带具体职业"的地方，都是本轮有意留下的。每处都写了怎么改，不要只留一句"以后再说"。

判据要分清两件事：**可执行判断**（"如果是诗人就……"、按 `JobGaugeKind` 分支、职业专属数值常量）是违规；**按字段名转发**（`SimulatedCombatWorld` 上那几个 `SoulVoice`/`Repertoire` 属性，实现只有一行 `TryReadGaugeField`，世界不知道谁在读）不算判断，但它把职业词汇留在了世界侧，所以列进例外而不是当成干净的。

## `SimulatedPlayer.Default` 的默认职业是诗人（测试便利默认值）

`test/AEAssist4.Simulation/SimulatedCombatWorld.cs:244` 的 `Default` 是 90 级诗人。它是**测试便利默认值**，不是职业包内容：宿主的许多用例直接 `new SimulatedCombatWorld()` 就靠它起手（`Default` 只在 `Reset()` 与 `SetPlayer` 路径上用）。

- 为什么不改：`SimulatedPlayer.Default` 被直接点名 11 处（宿主测试 5、ACR 测试 6），但 `new SimulatedCombatWorld()` 有 115 处（宿主 29、ACR 86）靠它隐式起手——默认玩家换成中立职业，这 100+ 个用例的世界就都没有诗人量谱，凡是读歌/诗心/灵魂之声的断言要逐个改成显式 `SetPlayer`。改动面不是一个默认值，是半个测试面的语义前提。
- 怎么改：把 `Default` 换成中立职业（例如 `JobId.Gladiator`），再把依赖诗人数值的用例改成在夹具里显式 `SetPlayer` 一个诗人；两半（`test/` 与 `acr/test/`）要同批改，先数调用点再动手。

## `test/AEAssist4.Simulator` 的诗人场景是发布门禁的验收夹具（P4 明确不迁）

`test/AEAssist4.Simulator/DalamudMock/BardScenarioController.cs` 及其驱动的 `--ai-run` / `--combat-run` 是**验收夹具**：`--ai-run` 那行六阶段读数逐字进发布判据。它按"诗人这一个职业"写死（技能 id、状态 id、场景轴），因为门禁要钉的是一条完整的真实战斗，而不是通用场景框架。

- 怎么改：把它降级成"通用场景控制器 + 每职业一份场景数据"，诗人那份搬进 `acr/src/AEAssist4.JobPack.Bard`（世界数据面已经在 `IJobWorld` 里，缺的是 Dalamud mock 这一侧的驱动）；代价是 `--ai-run` 的读数要重新定基线，Simulator 也会第一次出现"按 `JobPackRegistry` 选场景"的分支。那是独立重构（P2 已把它列为不迁项），不是补丁。

## `PotionItemResolver` 的 job→主属性表是 Core 的游戏数据兜底

`src/AEAssist4/Framework/Services/PotionItemResolver.cs:25-26`（以及 `:18` 起的 switch）用一张 job→主属性表挑爆发药。它不属职业包内容：这是**游戏数据兜底**——没有包时（19 个非包职业）也必须有地方知道"这个职业吃哪种属性"；`IJobWorld.Potion` 只在包声明了才覆盖。

- 怎么改：优先搬进 `Framework/MemApi` 的游戏数据读取（`IMemApiData` 已经有爆发药清单，属性系数在 Lumina 的物品表里；要先确认那张表能给出系数）。另一条路是给 19 个非包职业各造一份"只声明药"的世界数据——能删掉这张表，但要新增 19 份空壳包，收益与成本倒挂。

## `SimulatedGaugeFieldId` 是"量谱槽位集"，不是职业表

`src/AEAssist4.JobPack.Contracts/SimulatedGaugeField.cs` 里那组 id（`ActiveSong`、`SoulVoice`、`Repertoire`、`MuseStacks`…）**不是**按职业切的：它是"模拟世界的一份量谱模型能暴露哪些槽位"的集合，任何职业的量谱模型都可以声明其中几个；诗人用 `ActiveSong`/`SoulVoice`/`Repertoire`/`Muse*`，机工用另一组。

- 何时要加：只有**新增量谱种类**才需要往里加 id，新增包职业不需要。加一个是改契约，要走上面的 ABI 流程（两个包、`TestJobPack`、快照）。
- 代价（为什么不改字符串键）：换成字符串键能去掉"加一个槽位要改契约"，但会同时改写 `SimulatedGaugeField` 的相等性与哈希、所有规则表/条件表的字面量、`TryReadGaugeField` 的调用点与 `JobGaugeModel` 的字段身份——那是另一个工程量，P4 明确不碰枚举设计。

## `SimulatedGaugeField` 的职业工厂与中文显示名留在 ABI 里

`src/AEAssist4.JobPack.Contracts/SimulatedGaugeField.cs:14-66` 有一批 `SimulatedGaugeField.ActiveSong(...)`、`.SoulVoice(...)`、`.Heat(...)` 这样的工厂，外加中文显示名（`:11`/`:65` 用 `#pragma warning disable AEAS0001` 豁免"字面量不许含中文"那条）。两个职业包的动作表直接引用它们（`BardActionTable.cs:210`、`MachinistActionSpecs.cs:10`），所以它们不能只是 id——规则表要能写"这条动作把 `SoulVoice` 加 5"。

- 为什么留着：字段身份与"人怎么读它"是同一件事的两面，拆开会让 70 多个规则字面量各写一遍显示名；而且这层已经在 ABI 里，动它等于动全部包的规则表。
- 怎么改：把工厂与显示名从 ABI 挪进包（每个包一份 `BardGaugeFields`），ABI 只留 `SimulatedGaugeFieldId` 枚举与裸 `SimulatedGaugeField` 构造。代价是规则表字面量全改一遍，且"同一个字段在两个包里显示名不同"会变成允许的——那正是要避免的（诊断行与训练脚本按名字解析）。所以这条大概率一直留着。

## `JobGaugeModel.SongProcCount` 是中立抽象里的职业钩子

`src/AEAssist4.JobPack.Contracts/JobGaugeModel.cs:58` 的 `virtual int SongProcCount => 0`，默认 0，只有 `BardGaugeModel` 覆写（对应真机 `WORLD songProc.checkIndex`），世界侧在 `SimulatedCombatWorld.Gauge.cs:160` 原样转发。

- 为什么留着：它是模拟侧的探针量（不进 `CombatFrame`、不参与判定），没有任何宿主消费者；挪进包意味着世界要么反射、要么为"某个职业想报一个计数值"开一个通用字典——两条都比一个返回 0 的 virtual 更差。
- 怎么改：如果真出现第二个需要它的职业，把它改成 `IReadOnlyList<(string Name, int Value)> ProbeCounters` 这类通用形状（一次 ABI 变更），而不是加第二个职业命名的 virtual。

## `MemApiJobGauge` 里的诗人/机工结构适配

`src/AEAssist4/Framework/MemApi/MemApiJobGauge.cs:108-113`（`MapSong`）与 `:300-314`（`MapCoda`）把 Dalamud/FFXIVClientStructs 的诗人字段映射成契约类型；这是 `IJobGaugeSource` 的实现体，19 个非包职业各自也有一段。

- 为什么不可去：宿主独占 Dalamud 与 FFXIVClientStructs（职业包不引 Dalamud，这是硬边界），所以"内存结构 → 契约类型"这一跳只能写在宿主。包拿到的是已经 typed 的 `IJobGaugeSource`，它不碰内存布局。
- 怎么改：改不了，也不该改；这条列进例外是为了让后来人知道"看到诗人字段出现在宿主，不一定是漏搬"。真正的判据是：这里只做**结构到契约**的搬运，不出现职业规则（钳位、歌时长、判定概率都在包里）。

## `SimulatedCombatWorld.Gauge.cs` 上按字段名转发的属性

`test/AEAssist4.Simulation/SimulatedCombatWorld.Gauge.cs:148/152/160/172-185` 有 `SoulVoice`、`Repertoire`、`SongProcCount`、`MuseStacks`、`MuseRemainingMs`、`EthosStacks`、`EthosRemainingMs` 七个公开属性，实现都是一行 `TryReadGaugeField` 转发（其中 `SongProcCount` 走 `_gaugeModel.SongProcCount`）。

- 为什么留着：ACR 侧测试与探针读这些名字比读枚举更直观，且它们**不构成职业判断**——世界不知道调用方是谁，无包时一律读不到。
- 怎么改：改成 `TryReadGaugeField(SimulatedGaugeFieldId.MuseStacks, out var stacks)`，把调用点从属性改成方法（ACR 侧约 40 处）。收益是把职业词汇从世界侧彻底清掉，代价是一批可读性；P4 判断不值得，列在这里等下一次大改。

# 验证

```powershell
dotnet build AEAssist4.sln -c Debug -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~JobPack|FullyQualifiedName~JobGaugeMapping"
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run
```

`--ai-run` 是端到端那条：它从 `Output/<配置>/ACR/` 装职业包、用包的世界数据铺模拟环境、按诗人跑道跑六个阶段。读数变化要么是策略变了，要么是包的世界的数字变了，两者都得能解释。
