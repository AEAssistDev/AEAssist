# 给一个新职业加职业包

模拟战斗世界（`test/AEAssist4.Simulation/`）不认识任何职业：动作表、量谱规则、量谱模型、时间口径全在职业包里，
世界只通过 `IJobWorld` / `JobGaugeModel` 这两个抽象跟职业内容打交道。这份文档是"加一个职业要动哪些文件"的操作清单；
ABI 的逐成员语义与失败降级见 [contracts/job-pack-v1.md](contracts/job-pack-v1.md)。

先读 `test/AEAssist4.Simulation/AGENTS.md` 的「量谱与 proc」与「明确不模拟」两节——那里写了世界在哪一层停下、哪两条结构不许破坏；
再看 [contracts/job-pack-v1.md](contracts/job-pack-v1.md) 的「已知例外」，那是"宿主与世界里还剩哪些职业痕迹"的完整清单。

## 0. 先确认你要的是哪一种"加职业"

| 你想要的 | 要做的事 | 动契约吗 |
|---|---|---|
| **只是让世界举着某个职业的量谱跑**（它有槽位、不改它的字段） | 什么都不用做：`SetGauge` 认得出这个种类（`ForGauge` 命中包）就按包新建一份模型并 `SetPayload`，认不出就原样存下（世界不解释它），帧照发 | 不需要 |
| **让这个职业的动作能改量谱、条件能读它的字段** | 走下面第 1–7 步，写一个职业包 | 不需要（21 个槽位已在契约里） |
| **游戏加了新职业、契约里还没有它的量谱种类** | 先给 `JobGaugeKind` 与 `JobGaugePayload` 加槽位，再走第 1–7 步 | **需要**（`CombatFrame` 的字节预算见 `test/AEAssist4.CombatRoutine.Tests/Contracts/ContractsAbiPhaseOneTests.cs:24`） |

下面按第二种写——那是加职业的常规工作量。

## 1. 新建包工程

放在 ACR 半边（职业内容是 ACR 的，不是宿主的）：

```text
acr/src/AEAssist4.JobPack.<Job>/
    AEAssist4.JobPack.<Job>.csproj
    <Job>JobPack.cs            IJobPack 的实现
    <Job>JobWorld.cs           IJobWorld 的实现
    <Job>JobClient.cs          IJobClient 的实现
    <Job>ActionTable.cs        动作表（世界数据）
    <Job>GaugeModel.cs         量谱模型（可变量谱状态）
    <Job>ProbeTracker.cs       WORLD 行的职业段
```

csproj 里两条属性决定宿主认不认得出它：`AssemblyName` 必须是 `<包目录名>.jobpack`、
`OutputPath` 必须落到 `$(AcrOutputDir)<包目录名>\`（照 `acr/src/AEAssist4.JobPack.Bard/AEAssist4.JobPack.Bard.csproj:11` 与 `:12`）。

引用只有三条，都在 `ProjectReference` 上：`AEAssist4.CombatRoutine.Contracts`、`AEAssist4.JobPack.Contracts`（两条都 `Private="false"`，
运行期由宿主提供同一份类型身份）与 `AEAssist4.Analyzers`（`OutputItemType="Analyzer"`，让 AEAS 诊断在包上也生效）。
**不要**引用 Core、不要引用 `test/AEAssist4.Simulation`：宿主与模拟器都不许引用 `acr/`，反过来也一样。

## 2. 实现 `IJobWorld`

契约在 `src/AEAssist4.JobPack.Contracts/IJobWorld.cs:7`，逐成员语义见 [contracts/job-pack-v1.md](contracts/job-pack-v1.md)。

| 成员 | 一句话 |
|---|---|
| `Actions` / `ActionsForLevel` | 完整动作表 / 按等级过滤后的动作表 |
| `Potion` | 这个职业吃哪瓶爆发药，没有就 `null` |
| `Timing` | GCD 毫秒与复唱组、DoT 节拍、默认动画锁 |
| `GaugeRules` / `DamageModifiers` / `RateModifiers` | 量谱累积规则 / 增伤 / 速率修正 |
| `PotencyScalings` / `LinearPotencyScalings` / `HitScalings` | 威力按条件改写 / 按属性线性缩放 / 命中段数 |
| `CreateGaugeModel` | 造一份**新的**可变量谱模型（每个世界一份） |
| `TryReadGaugeField` | 按字段身份读一份载荷里的读数（宿主钳位诊断会用） |
| `TryGetActionId` | 目录 key → 游戏动作 id（`--combat-run` 用） |

三条硬要求：

1. **不许返回共用实例**：`CreateGaugeModel` 每次调用都要新建。共用实例会被多个世界互相改对方的量谱，
   症状是"单跑绿、全量跑红"；隔离断言在 `acr/test/AEAssist4.CombatRoutine.AcrTests/World/SimulatedGaugeEffectTests.cs`。
2. **`Timing` 是唯一的职业时间口径**：世界在 setup 时按玩家职业取一次（`test/AEAssist4.Simulation/SimulatedCombatWorld.Timing.cs:24`），
   之后复唱就绪、DoT 节拍、附加 GCD 校验都读它。不要在世界里再写一份。
3. **世界数据不带行为**：这张表只描述"这个动作有什么效果"，不写"什么时候该放它"——选招是 ACR 包的事。

## 3. 实现 `IJobClient`

契约在 `src/AEAssist4.JobPack.Contracts/IJobClient.cs:7`，这是真机侧：

- `TryReadGauge(IJobGaugeSource source, out JobGaugePayload payload)`：从一个 `IJobGaugeSource` 的 21 个 typed 原始读数里
  选槽位、算派生值，拼成载荷。返回 `false` 表示"这一帧读不出量谱"，宿主会落到非包兜底。
- `GaugeBounds`：字段名 → 合理上界。**钳位的上界按官方职业技能表写**（诗人的灵魂之声 0..100、Army's Paeon 的诗心上限 4）——
  那是内容知识，别照抄别的职业的数。宿主的钳位诊断只记一条 `GaugeAnomaly` 字段名，不拦帧，所以钳错的后果是
  "推演里出现真机上不可能出现的读数"，而不是"帧被丢掉"。
- `CreateProbeTracker`：每个探针一份的跨帧状态。
- `TryReadTimelineField`：时间轴 `jobGauge` 条件要的字段读数。字段名与 `IJobWorld.TryReadGaugeField` 同口径。
- `StatsDebugFields`：统计面板要展示的字段。

包只看契约形状，不碰 Dalamud、不读内存：`IJobGaugeSource` 的宿主实现是 `IMemApiJobGauge`
（`src/AEAssist4/Framework/MemApiInterface/IMemApiJobGauge.cs:14`）。

## 4. 实现 `IJobPack`

`src/AEAssist4.JobPack.Contracts/JobPackContracts.cs:7` 六个成员：`Id`、`Job`、`GaugeKind`、`FactsHash`、`World`、`Client`。
`Job` 与 `GaugeKind` 是注册表的两个键；`FactsHash` 是事实内容的指纹。包实例是单例，**不许有可变字段**——
跨帧状态只能放 `JobGaugeModel` 或 `IJobProbeTracker`。

`WORLD` 行的骨架来自契约里的 `JobProbeLines`（`src/AEAssist4.JobPack.Contracts/JobProbeLines.cs:18`）：
拿 `JobProbeLines.Begin(...)` 起行，再用它的 `Field` / `Tri` / `AppendGauge` 这些**职业中立原语**拼字段。
**不要自己发明分隔符或行首**；但职业专属的字段名、行内顺序、来源标签**归你的包**（诗人在
`acr/src/AEAssist4.JobPack.Bard/BardProbeLines.cs` 与 `BardProbeTracker.EmitGauge`，可以作为样板）——
契约里不放任何职业字段名。
`gauge` 行是**两段式**：宿主在首帧与 `JobGaugeKind` 变化时先写 `gauge=<Kind>`（职业中立，没有包也写），
tracker 要报职业专属读数就在同一行后面自己追加 `:字段=值`（诗人的 `BardProbeTracker.EmitGauge` 是样板）；
既然宿主已经写了这一行，tracker 就**不要**再发第二条 `gauge`。`JobProbeLines.AppendGauge` 只写种类。
**不要自己拼字符串**：token 表是 `docs/world-probe.md` 里那张，也是训练器与外部脚本的输入格式。

## 5. 事实从哪来

职业事实（动作 id、状态 id、量谱字段表）只有一份来源：

| 职业 | 事实来源 | 写入方式 |
|---|---|---|
| 诗人 | `acr/config/` 下的数据经训练器导出成 `facts.json`，再生成代码 | `dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll facts-export --out=artifacts/codegen/facts.json` 后 `dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --generate`（默认输出 `acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs`，见 `acr/tools/AEAssist4.JobFacts.Codegen/FactsCodegen.cs:18`） |
| 机工 | 手写常量 + 自己算哈希 | `acr/src/AEAssist4.JobPack.Machinist/MachinistJobFacts.cs`，哈希由 `MachinistJobFacts.ComputeFactsHash()`（`MachinistJobFacts.cs:175`）算 |

生成物里的 `GeneratedFacts.FactsHash`（`acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs:34`）直接喂给 `IJobPack.FactsHash`。
`--verify` 做逐字节校验，发布门禁里跑的就是它（`artifacts/gate-run.ps1:154`）：生成物与 `facts.json` 不一致就红。
事实的字段与生成规则见 [brd-facts-v1.md](../../acr/docs/contracts/brd-facts-v1.md)。

## 6. 注册入口

**不需要写注册代码**。宿主启动时扫 ACR 根目录的每个直接子目录，找 `<目录名>.jobpack.dll`（`src/AEAssist4/Framework/JobPack/JobPackCatalog.cs:24` 的后缀），
把里面的 `IJobPack` 实现实例化并注册（`JobPackCatalog.cs:36`）；插件启动时调用一次（`src/AEAssist4/CoreEntry.cs:47`），
每次 `ReloadAll` 成功后重扫一次。

所以"装不上"只有四种原因，各有自己的告警（或没有）：

| 现象 | 告警 |
|---|---|
| 文件名不对（`BardAI.dll`、`jobpack.dll`） | 没有告警：宿主找不到那个文件名，这个目录被静默跳过 |
| dll 里没有 `IJobPack` 实现 | `loaded but declares no IJobPack implementation (contract identity mismatch?)` |
| 包自报的 `GaugeKind` 与 `World.CreateGaugeModel().Kind` 不一致 | `declares gauge=X but its world builds Y models; skipped` |
| dll 加载或构造抛异常 | `Failed to load job pack <path>: <类型>: <消息>` |

第三条是 P5 新加的门：注册表按 `Job` 与 `GaugeKind` 各写一把键，不自洽的包会把**另一个**职业的量谱回答者换掉，症状极难查——所以装载期就让它缺席。

## 7. 测试要补什么

| 面 | 补什么 | 位置 |
|---|---|---|
| 世界对账 | 用包的动作表铺一个世界，跑一段脚本，断言威力/命中/量谱读数 | `acr/test/AEAssist4.CombatRoutine.AcrTests/World/` |
| 探针行 | 触发一次动作，断言 `WORLD` 行里有本职业的 token | 同上（照 `SimulatedGaugeRuleTests` 的形状） |
| 时间轴字段 | 一条 `jobGauge` 条件读到本职业字段；读不到时判 `Unknown` | `acr/test/AEAssist4.CombatRoutine.AcrTests/` |
| 量谱映射 | 真机读数 → 载荷的槽位与派生值 | 宿主 `test/AEAssist4.CombatRoutine.Tests/Contracts/JobGaugeMappingTests.cs` |
| 事实哈希 | `IJobPack.FactsHash` 等于自己事实算出来的值 | `acr/test/AEAssist4.CombatRoutine.Fidelity/FactsReconciliationTests.cs:110` |
| 世界不变量 | 两个世界的量谱互不影响 | `acr/test/AEAssist4.CombatRoutine.AcrTests/World/SimulatedGaugeEffectTests.cs` |

宿主的合成包 `test/AEAssist4.HostTestKit/TestJobPack.cs:12` 是最小实现的参考：它还钉着"宿主机制测试不许依赖真实职业"。

## 8. 验证

```powershell
dotnet build AEAssist4.sln -c Debug -p:Platform=x64
dotnet build acr/AEAssist.ACR.sln -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64
dotnet test acr/test/AEAssist4.CombatRoutine.Fidelity -c Debug -p:Platform=x64
dotnet Output/Debug/Simulator/AEAssist4.Simulator.dll --ai-run
```

`--ai-run` 那一行是诗人跑道的读数；换了职业包之后它必须还是那一行——它不是"世界性质"，是门禁的基线。
ACR 侧的发布门禁见 `acr/docs/combat-routine-release-baseline.md`。

## 9. 世界侧仍然成立的四条

包的形状变了，世界的机制没变：

- 世界是**唯一持有可变战斗状态**的地方；时间由虚拟时钟推进，帧按 `ICombatFrameSnapshotSource` 回填。
- 量谱模型每个世界一份，`Clone` 在 fork 时用；世界不缓存包里的实例。
- 复唱组、GCD 毫秒、DoT 节拍都从 `IJobWorld.Timing` 来（`test/AEAssist4.Simulation/SimulatedCombatWorld.Timing.cs:24`），
  盘的默认值是职业中立的那一份，不是诗人的那一份。
- 钳位在包里，世界只负责"按字段读"（`test/AEAssist4.Simulation/SimulatedCombatWorld.Gauge.cs:92`）。

## 10. 一份实物参考

`acr/src/AEAssist4.JobPack.Bard/` 是这份清单的实物：动作表、量谱规则、量谱模型、探针行、事实生成物、`IJobPack` 的六个成员
在一个目录里。`acr/src/AEAssist4.JobPack.Machinist/` 是手写事实的对照。照它们抄，别照世界抄。
