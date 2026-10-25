# 给模拟器加一个新职业

模拟战斗世界（`test/AEAssist4.Simulation/`）不认识任何职业：诗人那套量谱知识全部在
`BardGaugeModel.cs` 里，世界只通过 `JobGaugeModel` 这个抽象跟它打交道。这份文档是"加一个新职业要动哪些文件"
的操作清单。

先读 `test/AEAssist4.Simulation/AGENTS.md` 的"职业接缝"一节——那里写了世界里还允许存在哪些职业痕迹、
以及哪两条结构不许破坏。

## 0. 先确认你要的是哪一种"加职业"

| 你想要的 | 要做的事 | 动契约吗 |
|---|---|---|
| **只是让模拟器能举着某个职业的量谱跑**（它有槽位、但不改它的字段） | 什么都不用做。`SetGauge` 会把它原样存下来（`SimulatedCombatWorld.Gauge.cs` 的 `_unmanagedGauge`），帧照发 | 不需要 |
| **让某个职业的动作能改它的量谱、条件能读它的字段** | 走下面第 1–5 步 | 不需要（21 个槽位已经在契约里） |
| **游戏加了新职业、契约里还没有它的槽位** | 先按 `src/AEAssist4.CombatRoutine.Contracts/AGENTS.md` 第 18 条给 `JobGaugePayload` 加**具名 `init` 槽位**，再走第 1–5 步 | **需要**（注意 `CombatFrame` 只剩 48 字节预算，见 `ContractsAbiPhaseOneTests.cs:24`） |

下面按"第二种"写——那是加职业的常规工作量。

## 1. 写那个职业的量谱模型

新建 `test/AEAssist4.Simulation/<Job>GaugeModel.cs`，照 `BardGaugeModel.cs` 的形状写一份：

必须实现的五个成员（`JobGaugeModel.cs` 里定义的抽象）：

| 成员 | 回答什么 | 诗人的例子 |
|---|---|---|
| `Kind` | 这个模型管哪个职业 | `JobGaugeKind.Bard` |
| `SetPayload(in JobGaugePayload)` | 从载荷里剥出本职业的槽位 | `_gauge = payload.Bard` |
| `GetPayload()` | 把本职业的量谱包回"恰好一个槽位非空"的载荷 | `new(JobGaugeKind.Bard, PayloadSchemaVersion, _gauge)` |
| `Apply(in SimulatedGaugeEffect)` | 照着效果改量谱（`Set` / `Add`），**并在这里钳位** | 设歌／加灵魂之声／加诗心；钳 100／4 |
| `TryReadField(field, out value)` | 读一个字段；读不到返回 `false` | 活动歌／灵魂之声／诗心／歌剩余 |

按需覆盖两个：

- `TimeScope`：量谱里有**会到期的字段**就报 `GaugeTimeScope.Timers`，同时实现 `AdvanceTime(deltaMs, procScript)`（诗人是歌计时 + 每 3 秒判定）。
- 静态的 `TryReadFieldOf(槽位, field, out value)`：**如果要支持"按一份指定载荷读字段"**（条件判定要用，
  见 `SimulatedGaugeRegistry.TryReadField`）。诗人把它实现成静态版，于是"读"完全不碰任何模型实例。

三条硬要求（写错了会有很深的坑）：

1. **读数不许窄化**：字段读出来统一是 `int`（`byte` / `long` 在这里转安全），阈值也是 `int`。把超出 int 范围的
   读数窄化会读成负数，条件判反。
2. **钳位写在这里，不写在世界里**。上界按**那个职业的官方职业技能表**写（诗人的灵魂之声 0..100、Army's Paeon
   的诗心上限 4）——那是内容知识，**别照抄别的职业的数**。宿主发布器只查结构、字段读数一律照原样发布
   （`CombatFramePublisher.RejectGauge`），所以钳错的后果不是"帧被丢掉"，而是"推演里出现真机上不可能出现的
   读数"；反向的危害同样真实：照抄了一个编错的上界，真机上必然出现的样本在世界里就永远造不出来。
3. **空槽位静默跳过**：量谱不在时不抛、也不编一个出来（与"这个动作在这个环境下没有量谱后果"同义）。

## 2. 给它的字段起身份

在 `SimulatedGaugeField.cs` 加字段：`SimulatedGaugeFieldId` 枚举加成员，`SimulatedGaugeField` 加一个静态
属性（`Id` + 显示名）。显示名会出现在动作失败的提示里（`Describe` 渲染"量谱 灵魂之声 不低于 20"这种句子）。

字段是**身份与显示名**，不是形状：它只回答"是哪个字段"，"怎么从载荷里读出来"在第 1 步的模型里。

## 3. 注册它

`SimulatedGaugeRegistry.cs` 两处：

- `CreateFor(JobGaugeKind.X)` 加一个分支 → 那个职业的模型。**每次调用都新建**一份：世界在 `SetGauge`
  时调它，之后 `Apply` / `AdvanceTime` 改的就是这一份。未注册的职业回 `null`，世界按"空量谱"当中转站。
- `CreateDefault()` 加一条分支 → 那个职业的"开工量谱"（如果没有初值，让它回 `SetPayload` 一个空载荷）。

**不许返回共用实例**：共用实例会被多个世界互相改对方的量谱，症状是"单跑绿、全量跑红"；两条隔离断言在
`SimulatedGaugeEffectTests`。

## 4. 声明它的动作与累积规则

在 `SimulatedActionSpec.cs` 里加那个职业的一份技能表与累积规则表（照 `BardDefaults` / `BardGaugeRules` 的形状）。

- **动作的效果用通用工厂说**：`SimulatedGaugeEffect.Set(字段, 值, 时长)` / `SimulatedGaugeEffect.Add(字段, 增量)`。
  诗人那三个具名写法（`BardGaugeEffects`）是可选的糖，也可以给新职业写一组。
- **条件用字段说**：`SimulatedSkillCondition.GaugeAtLeast(字段, 阈值)` / `GaugeEquals` / `GaugeNotEquals` /
  `OwnsStatus(id)`。诗人那两条具名写法（`SongActive()` / `ActiveSongIs(song)`）同样是糖。
- **不要给世界加词汇**：如果确实需要一个新**操作种类**（不是新字段），才动
  `SimulatedGaugeEffectKind` 与世界里对应的转发；那种情况同时在 `AGENTS.md` 的"职业接缝"一节补一行说明。

## 5. 场景与驱动（模拟器那一侧，不属于世界）

- `test/AEAssist4.Simulator/DalamudMock/BardScenarioController.cs`：当前只有诗人场景。加新职业时照它的形状
  加一个控制器（或把场景枚举按职业拆一层），场景只做 setup，不持有会随战斗变化的状态。
- `test/AEAssist4.Simulator/CombatRunCheck.cs`：`--combat-run` 读的是世界上那三个诗人标量
  （`ActiveSong` / `SoulVoice` / `Repertoire`）与一套**诗人专属的计数基线**。换职业跑时要换读数与基线，
  并重新实测那组下界（AI 诗人跑道当前读数是 GCD 49 / oGCD 43 / 动作种 19 / 合计 92；阈值在 `CombatRunCheck.Verify`，它们是跑道的数，不是世界的性质）。

## 6. 验收：怎么知道真的接上了

| 判据 | 怎么验 |
|---|---|
| 世界代码没被改动 | `git status test/AEAssist4.Simulation/SimulatedCombatWorld*.cs` 应该是空的——**这一条是这份清单的核心**：接缝开对了，加职业不该碰世界 |
| 零分配没破 | `dotnet test test/AEAssist4.CombatRoutine.Tests -p:Platform=x64 --filter SteadyStatePublishingDoesNotAllocate`（要求精确 0 字节） |
| 确定性没破 | 同上的 `TheSameLongScriptProducesTheSameFramesAndReadings`（1200 步逐帧全等） |
| 量谱真在动 | 写一条按 `<Job>GaugeModel` 形状的用例：铺一份量谱 → 提交一个改量谱的动作 → 断言字段读数按声明变了 |
| 契约没被顶破 | `dotnet test test/AEAssist4.CombatRoutine.Tests -p:Platform=x64 --filter ContractsAbiPhaseOne`（`CombatFrame` 的 1280 字节上限） |
| 全量 | `dotnet test test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64`，以及 `--bard-smoke`（诗人场景仍要全绿） |

## 7. 一份实物参考

`BardGaugeModel.cs` 本身就是这份清单的实物：槽位读写、效果、钳位、计时、字段、初值六件事在这一个文件里，
世界那一侧只剩四个转发与三个兼容读数。照它抄，别照世界抄。
