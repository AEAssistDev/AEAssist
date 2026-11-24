# 世界探针（WORLD 日志）——真机读数对照离线模拟环境

模拟环境（`test/AEAssist4.Simulation`）里的复唱、动画锁、射程、充能、量谱、状态与目标几何都来自一份手写模型。
模型与真机不一致时，模拟器会给出真机上不成立的结论，而**这类偏差不会被任何测试自动抓到**（测试全跑在模拟环境里）。
世界探针把真机上**ACR 实际看到的那一帧**按固定字段写进主日志，模拟器与真机的差异因此可以逐字段比对。
实现是 `WorldProbe`（`src/AEAssist4/Modules/CombatRoutine/Diagnostics/WorldProbe.cs:41`）；行的骨架与通用字段在契约程序集的 `JobProbeLines`（行首、`Field`/`Tri`、只写种类的 `AppendGauge`），职业专属段的字段名归各职业包（诗人：`acr/src/AEAssist4.JobPack.Bard/BardProbeLines.cs`）。

## 怎么开、去哪儿拿

- **默认开着**。设置窗口「世界探针」一节可以关（`ConfigWindow.cs:73`），环境变量 `AEASSIST_PROBE=0` 也能整份关掉；
  `AEASSIST_PROBE=1` 优先于配置强制打开。采样间隔与是否输出状态列表在 `Configuration.Probe`（`Config/ProbeSettings.cs`）。
- 输出就在主日志里：`Output/<Debug|Release>/Log/<AEAssist4|Simulator>/Log-*.log`，每行以 `WORLD ` 开头。**不另开文件**——排查时用户交回来的
  本来就是这份日志，探针不该让它多交一份。
- 战斗中的量级约每秒 5~6 行（`tick` + `cd` 各 1 行，其余是每次提交/每次动作事件一行）。主日志是异步 sink，
  缓冲区满了会静默丢行；探针按固定节奏限流就是为了不把别的日志挤掉，见 `src/AEAssist4/Framework/AGENTS.md`。
- **GCD 与技能速度不在这里单独开行**：`use.dur` 是游戏复唱组给出的结果；要同时看输入（技能速度）和结果，
  用调试接口的 `stats` section：`/query?path=stats`（`PlayerStatsDebugStateProvider.cs:21`）。

## 一次真机实测的流程

1. 构建并部署插件（`dotnet build AEAssist4.sln -c Release` 或 Debug，取决于平时怎么装载）。
2. 进游戏，打一场**能完整跑 2~3 分钟**的训练假人或副本；想覆盖"战斗中切目标 / 出射程 / 断歌"就多打一会儿。
3. 退出或卸载插件（`CoreEntry.Dispose` 会先写 `WORLD stop` 摘要，再关日志，见 `CoreEntry.cs:144`）。
4. 把 `Output/<Config>/Log/<AEAssist4|Simulator>/Log-*.log` 交回来，或先跑一遍下面的报表：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/probe-report.ps1 `
  -LogPath 'Output/Release/Log/AEAssist4/Log-2026101812.log'
```

要把真机与模拟器摆在一起看，再传 `-Compare`：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/probe-report.ps1 `
  -LogPath 'real.log' -Compare 'Output/Debug/Log/Simulator/Log-2026101812.log'
```

模拟器那一份来自 `--combat-run`（同一条 `WorldProbe` 代码跑在模拟战斗世界上），所以字段名与真机逐字相同。

## 没有 WORLD 行时先查什么

1. **确认跑的是刚构建的那一份**。`Output/<Config>/AEAssist4/AEAssist4/AEAssist4.dll` 的修改时间必须晚于
   `WorldProbe.cs`；启动行 `AEAssist4 initialized ... buildUtc:` 给出该 dll 的构建时间（UTC），`logDir:` 给出
   实际加载目录，对照该目录下的 dll。dll 比源码旧时，一行都不会有。
2. 看启动后有没有 `World probe is not registered` 的 WRN。有它就是 DI 生成物没带 `IWorldProbe`：
   `obj/<Config>/generated/.../GeneratedRegistrations.g.cs` 里应有一行
   `services.AddSingleton<IWorldProbe, WorldProbe>();`。
3. 看设置窗口「世界探针」是否勾选，以及有没有 `AEASSIST_PROBE=0`（环境变量优先于配置）。
4. `WORLD start` 由第一帧驱动（`CombatRoutineService.cs:476`）。日志里连 `ACR heartbeat` 都没有，说明每帧管线
   没跑，先解决 ACR 加载/启用，不是探针的问题。

## 行格式

```
2026-10-18 12:00:00.000 | INF | WORLD tick | t=123456 | ... | job=Bard | lvl=100 | ...
```

- `WORLD <kind> | t=<毫秒>` 是固定前缀；其余是 `key=value`，用 ` | ` 分隔。
- 一个字段内的多个子值用 `,`，子值内用 `:`（如 `tgt=id:9,data:100,...`）。
- **`-` 表示读不到**，`1`/`0` 才是三态布尔的真/假。**不要把 `-` 读成 0**。
- `t` 是插件级单调毫秒（`IClock`），不是墙上时间；两次运行之间不能直接比绝对值，只能比差值。

| kind | 何时出现 | 回答什么 |
|---|---|---|
| `start` | 会话第一帧 | 版本、采样间隔、日志级别、机工AoE取证是否已打开（`mchAoe`）、`baseDir`（用来分辨真机/模拟器） |
| `tick` | 每 `SampleIntervalMs`（默认 1000ms） | 玩家/目标/执行窗口/遭遇/量谱/实体计数的整帧快照 |
| `cd` | 同上 | 所有「还在转」或「充能没满」的动作：`键:id:总时长:剩余:充能/上限:下一层:复唱组:射程:可用:解锁:转好:资源:读条` |
| `use` | 每次 `TryUseAction` 之后立即记录 | 提交瞬间的原始读数：`unlocked/lvlOk/ready/offcd/res/cd/next/dur/chg/chgBefore/grp/cast/range/rangeCheck` + 目标几何 + `ok/fail` |
| `blocked` | `ValidateLive` 拒掉一次提交 | 与 `use` 同一套读数 + `code`；回答"想动，是哪一条不让动" |
| `mchAoe` | 机工士打开「详细日志」时，每次战斗内的战技提交或探针记录到的校验拒绝；也记观察到的自身扇形战技事件 | ACR 帧的AoE开关、硬目标、玩家位置和朝向、逐实体位置／碰撞箱／可选状态、自己的毒菌剩余，以及相关动作就绪状态。用于按同帧数据重算扇形及溅射覆盖 |
| `accept` | 帧里出现动作事件 | 游戏自己认下的动作：`id/seq/at/lagMs/pending` + 当前窗口与量谱 |
| `miss` | 提交后 3000ms 没有等到事件 | 动作没被游戏认出来（或根本没执行）。`pending` 与 `lagMs` 是判据 |
| `lock` | 动画锁由非 0 回到 0 | 这一段的 `peak/spanMs` 与首尾 GCD，用来判"这一发有没有把 GCD 推后" |
| `flags` | 遭遇/门控/区域变化 | `inCombat/boss/mission/deep/pvp/highEnd/lvlSync/weather/between/occupied/countdown` |
| `status` | 玩家或目标的状态集合变化（含剩余秒数跨秒） | `id:剩余:Param:来源`；来源 `s`=自己、`o`=他人。**`Param` 不是统一的"层数"**：多数可叠状态它是层数，DoT 状态里是每跳威力（真机 1200/1201 显示 40） |
| `gauge` | 量谱形状变化：**首帧**或 `JobGaugeKind` 变了 | 两种写法，看这一职业有没有专属 tracker。① 宿主那一行（所有职业都有，包缺席时也有）：只报种类，`gauge=Machinist`、`gauge=Bard`，因为一帧的 `JobGaugePayload` 只有一个槽位（`JobProbeLines.cs:97`）。② 诗人：同一行由 `BardProbeTracker.EmitGauge` 在种类之后追加细节，`gauge=Bard:song=…,last=…,remain=…,soul=…,rep=…,codas=a/b/c`。同一帧只会有一行：tracker 写了宿主就不再补（`WorldProbe.cs:631` 的 `EmitGaugeKindLine` 先看 `_trackerEmittedGauge`） |
| `songProc` | 诗心层数**上升**时（3 秒自然判定，或九天连箭直接给的那一层） | `songElapsed`（与判定同一口径：`45000 − SongRemainingMs`，夹到 `[0, 45000]`）、`boundaryIndex`（`songElapsed / 3000`，即这首歌唱到第几个 3 秒判定窗）、`checkIndex`（这首歌唱起第几次，切歌归零）、`repBefore/repAfter`、`soulBefore/soulAfter`、`source=ea\|trait\|natural`。九天给的那层**不占边界号**：同一个 `boundaryIndex` 可以再写一条 `source=ea`，边界抑制只管自然判定。用来回答"一首歌 14 还是 15 次判定"时，`source=ea` 要单独剔掉 |
| `muse` | GCD 总时长变化（一层加速上/下）、歌或诗心变化时 | `rep`（**当前歌**的诗心）、`museStacks`（当前恒 `-`）、`remainMs`（当前恒 `-`）、`gcdDurationMs`、`sourceSong`、`songRemain`。用它反推加速曲线，**不要**把 `rep` 当 Muse 层数（切歌后诗心归零） |
| `link` | 量谱变化（歌/诗心/**灵魂之声**改变）时，跟在同一次量谱变化的 `gauge` 之后（中间可能夹 `songProc`/`muse`） | 与变化同帧的 `rep/repDelta/song/songRemain/soul/soulDelta/soulSource`，加上**所有多充能动作**（`charges=键:充能/上限:剩余/总时长`）与当前目标的状态（最多 8 条，超出写 `,...`）。用来把"诗心 +1 → 碎心箭复唱 −7.5s"这类联动对齐到同一时间戳；`soulSource=ea\|proc\|gcd\|trait` 用来分辨灵魂之声 +5 跟九天连箭、判定还是跟 GCD |
| `events` | 事件批不完整 | `loss`/`reason`/`n`——**少报不是没有事件** |
| `stop` | 会话结束 | 计数摘要 + 每个动作的 `id/次数/动画锁峰值/GCD剩余范围/总时长/射程/读条` |

## 它怎么对照模拟环境与真机读数

下表逐条给出模拟环境当前的口径、真机读数与对应的探针行。

| 模拟环境当前的口径 | 真机读数 | 看哪一行 |
|---|---|---|
| 动画锁/复唱/状态时长/射程是手写数据（锁 600ms、歌 120s、Pitch Perfect 1s、DoT 45s、Blast Arrow Ready 10s、AoE 射程 12） | 每个动作真实的锁峰值、复唱与剩余、DoT 时长、射程 | `lock`、`cd`、`status`、`use` |
| 复唱/充能是自己按"资源条"算的 | 每个动作的 `dur/chg/grp` 与逐秒剩余 | `cd`、`use` |
| 射程按技能表声明值（默认 25）判 | 游戏 Action 表射程与 `GetActionInRangeOrLoS` 返回码 | `use.range/rangeCheck`、`blocked` |
| 等级→充能上限是常量 | 真机按等级算的 `chg/max` | `cd`、`use.chg/chgBefore` |
| 量谱效果/状态时长是手写声明 | 每次变化的真实歌/灵魂之声/诗心与状态剩余 | `gauge`、`status` |
| 诗心按歌内的 3 秒判定边界给，每次 80% 的独立伯努利（`BardGaugeModel.cs:369`，概率与间隔在 `BardGaugeFacts.cs:79`、`:90`），诗心变化联动碎心箭复唱 −7.5s | 诗心每次变化的时刻、同帧碎心箭充能与目标 DoT 剩余 | `link` |
| **贤者的叙事谣的诗心不显示层数**（真机 `rep` 恒 0），它的效果是即时减碎心箭/死亡箭雨复唱 7.5s，但每次获得诗心仍给 +5 灵魂之声 | 碎心箭 `cd` 相邻采样出现整 7500ms 的额外下降；九天连箭在贤者段那一发只有 `soulDelta=5` / `soulSource=ea`，没有 `songProc` | `cd`（1s 采样）+ `link`（`link` 按量谱变化触发：`rep` 没变但 `soul` 变了照样写） |
| 事件来源只有"序号推进才认" | 认出来的延迟、认不出来的那一发 | `accept.lagMs`、`miss` |
| 模拟器按 100ms 步长推进 | 真机帧间隔 | `tick.gapMaxMs/gapAvgMs` |
| 一首歌的判定次数按"歌内每 3 秒一个边界、每次 80% 成功"推（`BardGaugeModel.cs:424` 的边界口径），研究资料说 14 次、代码推出 15 次机会 / 平均 12 次成功 | 每首歌实际涨了几次诗心、每次在歌里的第几秒 | `songProc`；数 `checkIndex` 的最大值 |
| 灵魂之声按每获得一层诗心 +5 记（`BardGaugeModel.cs:420`，常量在 `BardGaugeFacts.cs:76`） | 每次灵魂之声变化跟着哪一类事件 | `link.soulDelta` + `soulSource`；`songProc.soulBefore/After` |
| 军神加护按 1/2/3/4 层加速 1%/2%/4%/12%、最多 4 层（曲线在 `BardGaugeFacts.cs:43`，映射在 `BardGaugeModel.cs:33`，上限 `BardGaugeFacts.cs:66`、时长 `:63`） | 每层对应的 GCD 总时长，以及切歌前的诗心层数（`songProc`/`gauge`） | `muse.gcdDurationMs` + `muse.rep`（反推 `1 − gcd/2500`）；**`museStacks` 读不到**（见下） |

## 读这些数时要注意

- **探针读的是帧，不是另采一份游戏事实**。ACR 看到什么就记什么（`WorldProbe.cs:149`）；只有动画锁、占用状态与提交瞬间的
  原始读数走 `IMemApiAction` / `IMemApiAura`（帧里没有这几样）。
- **`use` 行是提交之后、`accept` 行是下一帧**。两者之间隔着游戏的一帧与网络；`lagMs` 就是那段。
- **`use.chgBefore` 是"这一发打出前"的层数，取帧快照**：帧在每帧开头采样，提交发生在帧被消费的过程中，
  所以帧里的 `CurrentCharges` 还没扣掉这一发。`chg` 是提交之后实时读的，多充能动作正好比它多 1
  （3 层打碎心箭：`chg=2/3`、`chgBefore=3`；**修前按 `chg` 记会得到"0 层打出碎心箭"这种物理不可能的行**）。
  同一帧里同一动作被提交多次时（合成帧/测试可以这样），第二行扣掉本帧已经成功提交掉的层数（3 → 2）。
  **只给有充能池的动作写**：上限 ≥2 的多充能动作（碎心箭/失血箭/死亡箭雨）帧里就认得出；单层池
  （九天连箭、侧风）与普通动作在帧上同形——`MaximumCharges` 都是 1——所以由包声明
  （`IJobProbeTracker.HasChargePool`，诗人包声明了这两个）。其余动作写 `-`；道具/药水没有这个字段，
  走另一套读数。`-` 也表示帧里没有这条动作或读不到，`0` 才是真的 0 层。
  `blocked` 行带同一列，取值是"想打的那一刻"（被挡下的提交没有扣层数）。
  窗口库存账（`analyze inventory` 的 `c`）要的就是这一列。
- **`mchAoe` 和对应的 `use`、`blocked` 或 `accept` 用同一个 `t`**。`source=use/blocked` 保存 ACR 原始决策帧，`source=observed` 保存框架发现动作序号变化的帧（包括手动施放），不等于服务器命中。`entities` 不另做筛选；每条是 `对象ID:数据ID:类别:敌对:可选中:死亡:x,y,z:碰撞箱半径:自己的毒菌剩余毫秒`，分号分隔，`entityCount` 以已发布的实体表为准。`actions` 比 `cd` 多 `规范ID:可用性` 两列，并包含已就绪条目。
- **道具/药水走另一套字段**：`owned` / `itemActive` / `itemRemain` / `itemTotal` / `itemElapsed`（来自 `ReadItemState`），
  不会出现动作侧的 `unlocked/ready/chg/grp`——那些读法对物品 id 是另一套语义。
- **`cd` 只报冷却中/充能未满的条目**。已就绪的条目不下发，`use` 行里有它们那一刻的完整读数。
- **`status` 的最后一个数值是 `Status.Param`，不能一律当层数**：多数可叠状态它是层数，DoT 状态里是每跳威力
  （真机 1200/1201 显示 40）。判 DoT 在不在看 id 与剩余时间，不要看这个数。
- **`lock` 的 `peak`/`spanMs` 是毫秒**：真实适配器已把 `ActionManager.AnimationLock` 的秒换算成毫秒
  （`MemApiAction.cs:55`）。`peak` 是采样到的峰值（会漏掉两帧之间的一小段），`spanMs` 含一帧检测误差。
- 探针的任何读取失败只让那一行少一个字段（`-`），**不会打断战斗链**；故障本身会留一条限流的
  `WORLD probe fault in ...` Warning。
- 探针**不进** `_diagnosticsEnabled` 门控（那是调度诊断的开关）：它由自己的配置控制，因为"模拟保真度"与
  "开不开调度诊断"是两件事。
- **`songProc.checkIndex` 是探针自己的计数**：从它第一次看到这首歌算 1，切歌归零；它**不是** 3 秒边界号，
  边界号看 `boundaryIndex`（`songElapsed / 3000`；`songElapsed` 用 `45000 − SongRemainingMs`，与判定同一口径）。
  探针从第一次看到这首歌开始数，所以中途才开始记录的场次第一首歌会少算。**这几个数是相关性读数，不是机制合同**。
  相隔 123 ms 的两条 `songProc`（`songElapsed=2921` 与 `3044`）看着像同一个边界双记，但按量谱时钟它们是 2 869 与 3 047，分属相邻两个 3 秒窗，rep 也是 0→1→2 各 +1 一次——判双记要按 `boundaryIndex`，不能按墙钟差。
- **`songProc.source` / `link.soulSource` 是相关性标签，不是因果，也不是严格同帧**：
  `ea` = 这次变化落在最近一发九天连箭（3558）提交后的一个采样间隔（1000 ms）内，`trait` = 自上帧以来
  用过别的**非 GCD** 动作，`natural` / `proc` / `gcd` = 其余。`ea` 单独按"提交时刻 → 变化时刻"的时间差判，
  不走"自上帧以来"：真机上提交与量谱变化差 70–80 ms，中间还夹着若干帧，`Use` 事件又不推进
  tracker 的 `_lastFrameMs`，用帧窗口会把这一发判丢、再被 3 秒边界抑制整行吞掉（2026-11-22 真机木桩
  4 发九天全部如此，`source=ea` 一条没写出）。`link.soulSource=ea` 覆盖贤者段：那里 `rep` 不涨、
  没有 `songProc`，但 +5 灵魂之声照样要归因。探针看不到游戏为什么加层，别把标签当因果。
- **`muse.museStacks` 与 `muse.remainMs` 当前恒为 `-`**：帧上没有军神加护的层数与剩余时间
  （模拟器把 Muse 算在量谱模型内部，真机的状态 id 还没确认）。`gcdDurationMs` 才是能反推曲线的
  那一列；`rep` 是**当前歌**的诗心——切歌拿 Muse 的那一刻诗心已经归零，所以它**不是** Muse 层数。
  Muse 实际吃了几层，要看切歌前最后几条 `songProc`/`gauge`。

## 改字段之前

字段名与格式分两层：**职业中立的骨架**在契约程序集里的 `JobProbeLines`（`src/AEAssist4.JobPack.Contracts/JobProbeLines.cs:18`，行首在 `:24`：`Begin`/`Field`/三态布尔/`AppendStatuses`/`AppendActionState`/`AppendCharges`/只写种类的 `AppendGauge`）；**职业段的字段名归包**。宿主的 `WorldProbeLines` 只是转发骨架（`Begin` 在 `WorldProbeLines.cs:27`），行由 `WorldProbe` 攒：

- 诗人的行与字段：`acr/src/AEAssist4.JobPack.Bard/BardProbeTracker.cs:53`（`songProc`/`muse`/`link` 的 token 在 `acr/src/AEAssist4.JobPack.Bard/BardProbeLines.cs`）
- 机工：`acr/src/AEAssist4.JobPack.Machinist/MachinistProbeTracker.cs:18`

`gauge` 行是**两段拼起来的**，改它要同时看两边：种类那一段归宿主（`WorldProbe.EmitGaugeKindLine`，`src/AEAssist4/Modules/CombatRoutine/Diagnostics/WorldProbe.cs:631`，只写 `gauge=<Kind>`），诗人的字段段归 `BardProbeTracker.EmitGauge`（`acr/src/AEAssist4.JobPack.Bard/BardProbeTracker.cs:141`）。契约里的 `JobProbeLines.AppendGauge` 只负责前者——它不认识任何职业字段。

**改 token 名等于改 `tools/probe-report.ps1` 的解析与本文件的表**，三处一起改；只改一处的结果是报表安静地少一类数据。增减来源标签的取值（如 `soulSource` 增加 `ea`）不改 token 名，脚本按 `Kind` 通用解析不用动，但本文件的表与逐字断言的测试要同步。**新增字段**（如 `chgBefore`）不改既有 token：`Get-Field` 按 key 解析，`-Compare` 只对比 `dur/cast/range/grp/chg`，新字段不进对比列；但本文件的表、`use` 行的字段列表与测试要一起加。
