> 回答什么问题 / 读者 / 不回答什么：回答 B6 事件级保真度的**机读形状**——报告 schema、四个口径的精确定义、阈值文件与重定规则、首轮重定的读数与残差归因；读者是改保真度测量、重定阈值、判断「世界能不能拿来训练」的人。不回答世界怎么跑（见 `combat-simulation-dynamics` 与 `test/AEAssist4.Simulation/`）、不回答 KPI 口径（见 [brd-kpi-v1.md](brd-kpi-v1.md)）、不回答读数的叙述版（由命令现取）、不回答负结果（见 [ai-acr/negative-results.md](../ai-acr/negative-results.md) §13）。

# B6 事件级保真度契约（v2）

> 状态：**schema `brd-fidelity-v2` 已实装**（2026-10-26）。阈值完成**首轮重定**：初值 99 % / 95 % / 95 % 是预设，第一次 20 份 × 3 副本采集后按实测重定（见「首轮重定」）。重定不改变「B6 是硬闸」的语义，只改变门槛落点；残差逐条归因，不许只改表。
>
> **R1.4 起多了认证门**（`certification`，见「严格外部认证」）：棘轮管防退步，认证管"世界到底复现了日志没有"。两套判据并存，**认证没过不能拿棘轮的 `gate: pass` 顶替**。

## 命令

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll fidelity --all --generated-on=2026-10-26
```

- `--all` 跑三个参考集：`reference`→`lindwurm`、`reference-101`→`m1s`、`reference-102`→`m2s`（每个 20 份 parse）。
- `--set=<dir>` / `--fight=<id>` 单跑一个集；`--out=<path>` 覆盖单份报告落点。
- `--thresholds=<path>` 默认 `config/fidelity-thresholds.json`；`--report-only` 只报不判（`gate: "off"`，`passed: null`）。
- 退出码：0 = 三条门全过；1 = 有门未过；2 = 参数 / 数据 / 阈值文件错误。
- 同一输入两次运行**逐字节相同**（`generatedOn` 由参数给，不读墙钟）；`artifacts/` 是 gitignored 的本地证据。

## 报告 schema

单份 `artifacts/reports/fidelity/<fight>.json`：

| 字段 | 含义 |
|---|---|
| `schema` | 固定 `brd-fidelity-v2` |
| `fight` / `set` / `generatedOn` / `mode` | 判定上下文；`mode` 写明重放臂（forced、500 ms 队列、20 ms 步长） |
| `definitions` | 逐字写死 cast / dotWindow / dotScope / buff / damage / 控制臂的口径（下游读这段，不读注释） |
| `thresholds.cast/dot/buff` | `{ value, initial, measured, n, passed, recalibration{status,rule,metric,initial,measured,threshold,margin,compliant} }`；`passed` 是 `bool?` |
| `thresholds.damageSpread` | `{ value, measured, n, gated:false, passed:null, note }`——本轮不判门，绝不出现「`false` 但门仍过」 |
| `casts` | `{ matched, n, rate, skipped, split{gcd,ogcd}, direct{matched,n,rate} }`；`skipped` = 分母里世界执行不了的行（角色动作 7541/7548/7551/7554） |
| `dot` | `{ n, passedWindows, passed(bool), rate, emptyWindows, globalRecall, worldTickRatio, scope, coverage{onTargetWindows,totalWindows,offTargetWindows,onTargetTicks,offTargetTicks,excludedShare}, failures{coverageShortfall,coverageExcess,timing}, offTarget{boss,adds}, perStatus[], emptyWindows }` |
| `buff` | `{ statusId:141, n, matched, rate, anchored, unanchored, worldIntervals, dStartP50/P90, dEndP50/P90, logDurationP50, worldDurationP50, missing, durationMismatch, extra, semantic, causes{}, unmatchedExamples[], rawDiagnostic{}, diagnostics{songs[],coverage} }` |
| `dotExtraTicks` | `{ total, insideWindow, inUntargetable, targetDead, afterLogRemoval, unclassified, byTarget[], byStatus[], note }`；`total` = 落在**所有**日志窗口之外的 world 跳，`insideWindow` = 落在窗口内但 ±100 ms 对不上的另一类；两者**不相加**，桶之间优先级互斥 |
| `damage` | `{ canonical{available,n,unmeasured,meanRatio,spread,passed:null,gated:false}, direct{...}, note }`；`ADps=0` 是 `unmeasured`，不是 0 离散度 |
| `controls` | `{ identity{cast,dot,passed}, shift300{cast,threshold,passed}, dotShift400{dot,threshold,passed}, dotShift50{dot,threshold,passed} }`；`--report-only` 时全部 `passed:null` |
| `parses[]` | 逐份 `report/fight/n/cast/direct/dot{n,emptyWindows,passedWindows,rate,logTicks,worldTicks,offTargetWindows}/buffAnchored{n,matched,rate,missing,durationMismatch}/buffRaw{n,matched,rate}/damage{measured,canonicalRatio,directRatio}/events` |
| `casts.strict` | `{ matched, logTotal, worldTotal, recall, precision, missRate, unmatchedLog, unmatchedWorld, excluded, gcd{}, ogcd{} }`；R1.4 严格口径，见「严格外部认证」 |
| `certification` | `{ verdict, certifies, note, items[]{key,target,measured,numerator,denominator,status,detail} }`；R1.4 认证门，四态 `PASS`/`FAIL`/`UNTESTED`/`NOT-APPLICABLE`，见「严格外部认证」 |
| `reasons[]` | 拒绝原因计数（动作 id + 原因） |
| `blockedByHarness[]` | 测量臂做不到、`deployable` 不许拿它抬的事项 |
| `untested[]` | 本轮没测的项（量谱 / 诗心，需真机探针） |

`artifacts/reports/fidelity/summary.json`（`brd-fidelity-summary-v1`）是同一批读数的汇总：`gate: "off"|"pass"|"fail"`、逐副本 `passed`、阈值文件路径。

## 四个口径

| 事件 | 定义 | 判据 |
|---|---|---|
| **cast** | 规范臂 = 派生 proc 脚本 + 500 ms 输入队列接受 + 20 ms 步长；按 `(actionId, lane)` 一对一贪心匹配，`|执行时刻 − 日志施法时刻| ≤ 100 ms`；分母 = 日志里已映射的 GCD + oGCD | 每副本阈值（重定后见下）；另报 direct 臂（不喂 proc 脚本）作归因 |
| **DoT 窗口** | 窗口由日志 `applydebuff`/`refreshdebuff`（1200/1201，来源 = 诗人）开段，下一个同状态事件或战斗结束收口；窗口内数日志跳与世界跳（±100 ms 一对一）。**没有日志跳的窗口不进分母**（报 `emptyWindows`） | 世界跳数与日志跳数相差 ≤ 1，且至少 `日志跳 − 1` 跳匹配；率 = 通过窗口 / 有跳的窗口。仅统计重放目标（主 boss）；副目标 / add 的窗口被排除并按 `dot.coverage` 计量 |
| **buff** | 起始锚 = 施放该 buff 的动作的日志 `cast` 时刻（`applybuff` 前 1 s 内最近的同 id 施法；找不到记 `unanchored`）；结束边比**时长**（世界 `end − start` 与日志 `removebuff − applybuff` 相差 ≤ 300 ms）。**只判 141（Battle Voice）**——歌 buff 的日志覆盖不可靠，降为 `buff.diagnostics` | 率 = 匹配的 141 区间 / 日志 141 区间；`missing` / `durationMismatch` / `extra` 分类上报 |
| **damage** | 逐 parse 的威力比值离散度（`(max − min) / mean`） | 计划写 < 50 %；**本轮不判门**：旧值 24.2 % 来自 scheduler 臂，规范臂换成直接世界后 lindwurm 为 50.4 %，口径不可比，先只报读数 |

### 为什么 buff 以「动作」为锚

日志里 141（Battle Voice）的 `applybuff` / `removebuff` 比动作的 `cast` 时刻**整体晚约 620 ms**（20 份 lindwurm 的 p50 = p90 = −624 / −621 ms），这是日志侧的动画锁落账延迟，不是世界错误：世界在提交时挂 buff，日志在锁结束记 apply。把绝对时刻直接对齐会把 141 压到 0–8 %，量到的是日志口径。契约因此把起点钉在**动作**上、把终点钉在**时长**上——世界真正拥有的是「哪个动作挂的、挂多久」。

## 阈值文件

`config/fidelity-thresholds.json`，schema `brd-fidelity-thresholds-v1`：

```json
{ "schema": "brd-fidelity-thresholds-v1", "version": "7.5", "generatedOn": "2026-10-26",
  "fights": { "lindwurm": { "cast": 0.829, "dot": 0.66, "buff": 0.782 } } }
```

校验：未知副本 / 未知字段 / 缺三条之一 / 值不在 (0, 1] 一律退出码 2。这份文件是**裁定读数**，不是旋钮；`fidelity` 只读不改。

## 首轮重定（2026-10-26）

规则：`阈值 = floor(实测 − 2.0 个百分点, 0.1 %)`，夹在 `[0.60, 0.99]`，**永远不高于实测**。2.0 pp 是给「同一份数据重跑/机器差异」留的余量；它不是允许劣化的预算，因为下限一旦被踩到就是红。

| 副本 | 口径 | 初值 | 实测（n） | 阈值 | 余量 |
|---|---|---|---|---|---|
| lindwurm | cast | 0.99 | 0.850（5 943） | **0.829** | 2.0 pp |
| lindwurm | dot | 0.95 | 0.680（410 窗口） | **0.660** | 2.0 pp |
| lindwurm | buff（141） | 0.95 | 0.803（76 区间） | **0.782** | 2.0 pp |
| m1s | cast | 0.99 | 0.869（7 813） | **0.848** | 2.0 pp |
| m1s | dot | 0.95 | 0.851（530 窗口） | **0.830** | 2.0 pp |
| m1s | buff（141） | 0.95 | 0.890（100 区间） | **0.870** | 2.0 pp |
| m2s | cast | 0.99 | 0.806（7 591） | **0.785** | 2.0 pp |
| m2s | dot | 0.95 | 0.746（426 窗口） | **0.726** | 2.0 pp |
| m2s | buff（141） | 0.95 | 0.755（98 区间） | **0.735** | 2.0 pp |

实测按 `floor(实测 − 2.0 pp, 0.1 %)` 精确落盘：0.849571→0.829、0.850943→0.830、0.802632→0.782，其余同理。报告里的 `recalibration.status` 由「阈值 ≤ 实测 − 2 pp」推导，不是常量；任一值高于实测时状态是 `invalid` 且门必然红。

**2026-11-01 第二次重定（m2s 只动 `dot` 一条）**：第二个敌对落点从"默认关"翻成"默认开"（§59）之后，m2s 的
`dot-windows-main-target` 实测从 0.7465 变成 **0.7042**——掉的 4.2 个点不是世界变差，是**不再把另一个 boss 的
DoT 施加白送给主目标**（20 份 parse 里 371 发）。按同一条机械规则 `floor(0.7042 − 2 pp, 0.1 %)` = **0.684**：

| 副本 | 口径 | 初值 | 改前实测 | 改后实测（n） | 新阈值 |
|---|---|---|---|---|---|
| m2s | dot | 0.95 | 0.746（426 窗口） | **0.704（426 窗口）** | **0.726 → 0.684** |

这条是**口径变的机械后果，不是放宽门槛**：分母还是 426 个窗口，分子少的正是先前借来的那批；同一批数据里
`dot-all-targets` 的残差从 383 个窗口归 0（`offTargetWindows` 490 → 869 全进分母）。另外两条（`cast` / `buff`）
与另两个副本的所有阈值**一个字都没动**。

**2026-11-01 第三次：`dot` 实测涨了，阈值一个都不动。** §60 把"时间轴声明的不可选中段里 DoT 不跳"
补进世界之后，lindwurm `dot` 0.844 → **0.9293**、m2s 0.7042 → **0.7582**（m1s 不变）。按机械规则算
`floor(0.9293 − 2 pp)` = 0.909、`floor(0.7582 − 2 pp)` = 0.738，但**不据此上调**：这份文件是
「不许劣化的下限」，不是「跟随实测的目标」。`recalibration.status` 三条仍是 `recalibrated`
（`value <= measured − 2 pp` 成立），门也仍只看"有没有跌破"。**涨读数不改阈值、跌读数才按机械规则重钉**
——这条区分在 §59 那次（跌）与本条（涨）之间是同一个原则的两面。若将来读数又跌回去，先按机械规则
重钉阈值，再查是不是某个修复被撤了，**不要**因为某次到过 92.9 % 就把阈值抬到 0.90。

**这组数字是棘轮，不是保真度证书**：它保证「不比首次采集更差」，不保证「世界逐事件复现日志」。残差逐条归因如下；`deployable` 不能拿未归因的残差抬。

### 残差归因（哪些不是世界错、哪些是）

| 残差 | 量 | 归因 | 归属 |
|---|---|---|---|
| cast 未匹配 | lindwurm 290+247 / m1s 243+166 / m2s 530+428（日志侧+世界侧） | 拒绝集中在 `7409`（前提 3861/128 或 3666 不在场）、`36975`、`3558`、`16495`「当前不就绪」；有一类是 Battle Voice 在动画锁内被拒（>500 ms，队列吃不下）。2026-11-01 的 §61 把 `target: none` 从排除表里拿掉（它只削减日志侧分母、世界侧照样提交 ⇒ 只罚一侧），§63 把剩下那批推迟提交追到"排队等待量不含动画锁"、§64 又让只被锁挡住的 DoT 施法也重排队。**`7409` 那一类在 2026-10-30 被探针定性为 proc 序号对不上**：记录侧序号数"记录里第几发 GCD"，世界只给**成功提交**的 GCD 推进 `_weaponUseCount`，漏一发就整体差一位，`HawksEyeLookbackGcds = 12` 的回看只能吸收 1 位以内的错位；§23 改成逐发键之后 `3861` 从 308/946 抬到 442/667 | 重放臂的 GCD 时序保真（不是世界机制错）+ 重放单目标假设 |
| DoT 窗口未过 | lindwurm 0 / m1s 42 / m2s 70 | §64 之后 lindwurm 全过；m1s 剩下的是相位差（`tickCountDelta` 两端 ±9..±15 各一撮）与刷新链断；m2s 剩下的 70 个窗口全是 `coverageExcess`（世界比日志多跳），且 `ticksInUntargetable = 0`。m2s 另有**副 boss / add 的 DoT**（447 窗口 / 4 696 跳，占全部窗口的 51.2 %）留在 `dot-windows-main-target` 之外，计进 `dot.allTargets`（636/869 = 73.19 %） | 世界 + 测量臂（主目标子集） |
| 世界多跳 | lindwurm 100.0 % / m1s 96.6 % / m2s 100.0 %（全局召回） | m2s 的 116 % 来自世界在主目标身上继续跳，而日志的目标此刻切到副 boss / 离场。第二 boss 落点默认开之后（§59）那批跳被如实路由到第二个目标，§60 又把"时间轴声明的不可选中段里 DoT 不跳"补进世界，§64 再补上被动画锁挡住的 DoT 施法重排队 | 测量臂（单目标口径） |
| buff 缺失 | 三场 **0 / 0 / 0**（141；`buff-battle-voice` 76/76、100/100、98/98） | 2026-11-01 之前是 3 / 5 / 10，根因不是"世界没有区间"，是匹配器的止边只认时长一种证据：世界末端落在 `removebuff` 上时，"比时长"会差一个动画锁（见 §66） | 匹配器口径（已修） |
| buff 时长差 | p50 28–34 ms | 日志 `removebuff` 与 `applybuff` 的取整差，远小于 300 ms | 日志口径 |
| 歌 buff 语义 | 世界 66/54/54 区间 vs 日志 12–25 | 世界每次唱都挂 2216/2217/2218；日志只在对自身可见时记 apply。诊断率 74.1 / 81.8 / 100 %，样本只有 27 / 44 / 12 个区间 | 日志覆盖（`diagnostics`） |
| damage 离散度 | lindwurm 50.4 % | 臂换了（旧 24.2 % 是 scheduler 臂），不判门 | 口径 |

## 控制

| 控制 | 构造 | 期望 | 读数 |
|---|---|---|---|
| `identity` | 用规范臂自己接受的提交造一条合成序列，再走同一套测量 | cast / DoT 都 ≥ 99 % | **100 % / 100 %**（三场） |
| `shift300` | 把每个施法时刻整体 +300 ms 再测 | cast 低于阈值 | **0 %**（三场） |
| `dotShift400` | 规范臂自己的世界跳整体 +400 ms（超出 ±100 ms） | DoT 低于阈值 | **0 / 1.3 / 6.8 %**（lindwurm/m1s/m2s） |
| `dotShift50` | 同上 +50 ms（容差内） | DoT ≥ 99 % | **100 %**（三场） |

identity 证明「匹配器不丢分、时间戳口径自洽」；shift300 / dotShift400 证明「门槛能红」；dotShift50 证明「不是只有失败方向」。**四个控制都不证明世界对**——identity 的 DoT 侧用同一批跳构造，是自洽性检查，不是独立事件源。

## 严格外部认证（R1.4）

棘轮与认证回答**两个不同的问题**，读数不许互相顶替：

| | 棘轮（`gate`） | 认证（`certification`） |
|---|---|---|
| 回答 | 这一版比上一版退步了吗 | 世界到底复现了日志没有 |
| 判据 | 实测 − 2.0 pp（逐次重定） | 写死 99 / 95 / 95 / 100 |
| 未测 | 不区分 | 单列 `UNTESTED`，**整场认证不成立** |
| 用途 | CI 防退步 | 判断能不能拿这份世界做证据 |

### cast 的一对一匹配（§4.4 ①）

`casts.strict` 按 `(动作 id, 车道, 目标)` 一对一配对，容差 `|世界执行时刻 − 日志施法时刻| ≤ 100 ms`（**对 cast start**，不是对效果时刻）。一条日志事件不能匹配两条世界事件，反之亦然。两侧各报一个比例：

- `recall = matched / logTotal`：日志打过的，世界复现了多少；
- `precision = matched / worldTotal`：世界打的，日志里有没有；
- `missRate = (两侧遗漏之和) / (logTotal + worldTotal)`：单一汇总数。

**只报 recall 会把"世界多打一堆日志里没有的技能"读成满分**，所以两项都要有。目标归一进世界 id 空间（主目标 / 队友两个对象），日志里的 `target` 字符串不作依据——`FflogsSequenceImporter` 把"不是诗人也不是众数 boss"的一律标 `party`，而多目标副本里那些其实是第二 boss 与 add。

不可比的行进 `excluded[]` 并写明理由（车道不是 gcd/ogcd、guid 不在动作表、日志没记目标），**不从分母里静默消失**。

**整场汇总必须保住这三张表，不能只累加数量。** `FidelityFightRunner` 一开始把逐 parse 的
`.Count` 加进三个 `int`，构造整场的 `StrictMatch` 时又把三个列表位置填成字面量 `[]`：于是
`matched` / `logTotal` / `worldTotal` 是真数，而 `unmatchedLog` / `unmatchedWorld` / `excluded`
**恒为 0**。这比报错更坏——数字看起来干净，而"世界侧有几百发没配上"这件事在整场读数里没有
任何地方能看见，precision 的分母也就解释不了自己。2026-10-30 实测三副本：
`unmatchedWorld` 464 / 136 / 305、`unmatchedLog` 297 / 464 / 679、`excluded` 424 / 42 / 53。
判据是加法恒等式 `matched + unmatchedLog == logTotal`、`matched + unmatchedWorld == worldTotal`，
回归测试 `FidelityGateTests.TheFightSummaryKeepsTheUnmatchedEventsItCounts`。**这条测试写完头两版
都是假绿**：合成夹具里世界逐条复现，`unmatchedWorld` 天然为空，把列表换回 `[]` 照样通过——
必须让夹具真的留下一条配不上的世界事件（oGCD 录在 GCD 中间、动画锁还剩 400 ms，重排队推出
100 ms 窗口）才撞得出来。

### 2026-11-01：`unmatchedLog` 与 `unmatchedWorld` 有 689 条是同一件事（§62，故意不改）

`cast-recall` 的 956 条残差（60 份 parse）逐条追到世界侧后，只有三类：

- `hasAny=False`：**0 条**（没有一条是"世界根本没试过"）；
- 267 条有同键**失败**尝试——真缺口（`当前不就绪` 220、`前提不满足` 60、`目标已死亡或不可选中` 21、`skipped` 17）；
- **689 条有同键且被接受的尝试**——世界确实打了这一发。

那 689 条的形状完全一致：同键、`RecordedAtMs`（= 日志行的 `row.T`）与日志事件差 **0 ms**、
`SubmittedAtMs` 与日志事件差 **> 100 ms**。按 `SubmittedAtMs − RecordedAtMs` 给 21 080 条被接受的
事件分桶：`=0` 14 199（67.4 %）、`1–100` 6 192（29.4 %）、`> 100` **689（3.3 %）**——与
`unmatchedWorld` 的 689 **完全同一个数**。一条物理事件在两侧各记一次残差。

**把锚点换成 `RecordedAtMs` 会让 recall 98.75 % / precision 100.00 %，但那是同义反复**：
`RecordedAtMs` 就是 `row.T`，重放逐行按 `row.T` 调 `TryUseAction`，换完测的不再是"世界复现得准不准"
而是"重放有没有按顺序读文件"。**故意不改**，理由与三条可复用见 `docs/ai-acr/negative-results.md` §62。

它揭示的真问题是**重放时序保真**：689 条提交比日志晚 100–500 ms，其中 724 条走过重排队
（101–300 ms 占 668 条）。要修得先答"那 100–300 ms 是 GCD/复唱真没好（日志那一发是提前排队），
还是重放的等待策略太粗"——前者意味着匹配器需要"同一事件被推迟"这个新语义，**是设计决定，不是一处常量**。

### 时间偏移（§4.4 ②⑥）

`MatchWithOffset` 只接受**一个全局偏移**，API 里没有逐 parse 搜最有利偏移的形状。没有 calibration 拟合时不施加任何偏移，只用可观测的 t=0 对齐——这是 §4.4 ⑥ 允许的形态，因此 `time-offset-policy` 报 `NOT-APPLICABLE` 而不是 `UNTESTED`。

### 八项认证维度

顺序即契约（JSON `items[]` 的数组顺序）：

| key | 判据 | 分母 | 现状 |
|---|---|---|---|
| `cast-recall` | 99 % | `casts.strict.logTotal` | FAIL（三副本 95.1 / 96.9 / 93.0 %） |
| `cast-precision` | 99 % | `casts.strict.worldTotal` | FAIL（95.8 / 97.9 / 94.3 %，2026-11-01 起） |
| `dot-windows-main-target` | 95 % | 主目标 DoT 窗口 | **PASS / FAIL / FAIL（100.0 / 92.1 / 83.6 %）** |
| `dot-all-targets` | 95 % | 全目标窗口（`dot.allTargets`） | **已变实测项**（PASS / FAIL / FAIL：100.0 / 82.38 / 73.19 %） |
| `buff-battle-voice` | 95 % | 141 的锚定区间 | **PASS / PASS / PASS（100.0 / 100.0 / 100.0 %，2026-11-01 起）** |
| `key-buffs-beyond-141` | 95 % | 世界建模的其它自身状态 | PASS / PASS / PASS（97.1 / 97.6 / 95.8 %，2026-11-01 起） |
| `critical-mapping` | 100 % | 直伤**发动**（两侧同粒度：日志按 `packetID` 把多目标命中折成一次发动，见下） | FAIL（94.58 / 95.32 / 91.93 %，逐动作见下） |
| `time-offset-policy` | — | — | `NOT-APPLICABLE`（无 calibration 偏移） |

`key-buffs-beyond-141` 的逐状态读数（m1s，`--set=reference-101`，2026-11-01 实测）：`125 100/100`、`128 100/100`、`2692 158/165`、
`2964 100/100`、`3861 917/946`、`3862 100/100`、`3863 97/100`；三首歌这一批 m1s 是 `2216 0/0`、`2217 0/0`、`2218 0/0`（该项排除 49 条道具状态）。
它从 `UNTESTED` 变成实测是 R1.4 的实质进展：**日志里一直有这些状态的 `applybuff` / `removebuff` 事件**，
此前读不到只是因为日志侧区间读取器的清单只列了 141 与三首歌（见下文"2026-10-30：读取器范围"）。
现在它是四条判据里最容易 FAIL 的一条，而那是真读数。

### 2026-11-01：`target: none` 只砍掉了日志一侧的分母（§61，已修）

`cast-precision` 的三场读数是 90.65 / 98.03 / 95.55 %——只有 lindwurm 特别塌。量出来的原因不是世界多打，
而是**排除表只惩罚一侧**：

`MeasureStrictCasts` 把日志里 `target: none` 的施法放进排除表（理由是"日志没记目标，世界里无从对齐"），
排除表**不在 `logTotal` 里**。可是世界那边对这一发照样提交、照样进 `worldTotal`——`DirectWorldReplay`
对每个动作的目标是确定的（敌对落点由 `HostileTargetFor` 决定、非敌对落点 `PartyMemberObjectId`），
与日志记没记 target 无关。于是这类事件在 precision 里被记成"世界多打了日志里没有的一发"。

实测（20 份 lindwurm parse，361 条 `target: none`，全是 118 / 25 785 / 7 405 / 7 408 这几个自身 buff
加少量 7409）：世界侧能配上 **346 条**。

| | 排除 `none` | 用世界同一条规则补目标 |
|---|---|---|
| `cast-recall` | 5 345/5 582 = 95.75 % | 5 691/5 943 = **95.76 %** |
| `cast-precision` | 5 345/5 896 = **90.65 %** | 5 691/5 896 = **96.52 %** |

recall 一分不涨、分母反而更全 ⇒ 涨的是"不再被自己的排除表罚分"，不是放宽。**判据没动**（仍 99 %），
三场 `gate=pass`，m1s / m2s 逐位未变（它们没有这类事件）。

做法：`target: none` **不进排除表**，改用世界同一条规则补目标（非敌对 → 队友 id、敌对 →
`TargetIdFor(hostile)`）。风险方向是保守的：如果某发敌对动作的 `target: none` 其实打在 boss2/add 上，
它会落到主目标、配不上、留在残差里——那不会白涨分。

回归：`ACastWithNoLoggedTargetStaysInBothDenominators`（三发里一发 `target: none` ⇒ `LogTotal == 3`、
排除表里没有它、两侧加法恒等式都成立）。变异：把 `none` 重新 `continue` 掉 ⇒ `Expected: 3 / Actual: 2` 单条红。

教训：**排除表必须两侧同时排除**，否则它一边赦免日志、一边继续惩罚世界。写排除规则时先问
"另一侧对同一件事做了什么"。

### 2026-11-01：`buff` 的止边只认一种证据（§66，已修）

`buff-battle-voice` 长期是 96.1 / 95.0 / 89.8 %（m2s 唯一 FAIL），`key-buffs-beyond-141`
同形（96.7 / 96.8 / 94.4 %）。两格共用同一个匹配器 `MatchAnchoredBuffIntervals`，
所以它们在 m2s 一起掉不是两个缺口，是一个缺陷的两个出口。

**起边一直是稳的**：`buffStartDeltaP50Ms = 0`、`startInside` 全过。掉的是止边。逐条打印没配上的
区间后看到决定性的形状：

```
st=125 anchor=513744 apply=514279 remove=529804 logDur=15525   wdur=16060   ← 差 535 ms > 300
```

世界区间的起点与施加 cast **逐毫秒相同**，止边却差 535 ms——正好是这一发的动画锁
（`applybuff − cast = 535 ms`）。再看已经配上的那批，偏移呈**双峰**：

```
we − remove ≈ −600 ms   ← 世界末端跟着 applybuff 走，"比时长"正好抵掉那个常量，能配上
we − remove =    0 ms   ← 世界末端落在 removebuff 上，"比时长"反而差一个动画锁，配不上
```

**此前只实现了一套口径。** 改法是止边同时看时长与绝对时刻，取更近的那一个：

```csharp
var endDelta = Math.Abs(worldDuration - logDuration);
var endAbsolute = Math.Abs(orderedWorld[candidate].EndMs - interval.EndMs);
if (endAbsolute < endDelta)
    endDelta = endAbsolute;
if (startDelta > BuffWindowMs || endDelta > BuffWindowMs)
    continue;
```

**为什么不是放宽**：起边一个字没动（仍只认 `cast` 锚点 ±300 ms）；两个口径都受
`BuffWindowMs = 300` 约束；关掉新证据做 A/B，m2s 的 141 回到 88/98、lindwurm 回到 73/76。

读数：`buff-battle-voice` **76/76、100/100、98/98 = 三场 100 %**；
`key-buffs-beyond-141` **1 129/1 162、1 572/1 611、1 516/1 583 = 97.1 / 97.6 / 95.8 %**
（m2s 由 FAIL 转 PASS）。`cast` 与 `dot` 的读数**逐位未变**，
`config/fidelity-thresholds.json` 一个字未改。回归
`AWorldIntervalThatEndsWhenTheLogRemovesTheBuffAlsoMatches`，变异把 `endAbsolute < endDelta`
改成 `false && …` ⇒ 单条红。

### 2026-11-01：`critical-mapping` 的分母混了两种粒度（§57，已修，§58）

`Missing` 一直被读成"世界没打出日志打出的每一发"。**其中大部分是结构差，不是漏打：**

- **日志侧**每个 `damage` 事件一条，而 FFLogs 对 AoE 能力**按目标各记一条**（`packetID` 相同、`targetID` 不同）；
- **世界侧**一次 `TryUseAction` 结算一条，重放是单目标结构，一发 AoE 在它眼里就是"打在
  `MainTargetObjectId` 上的 1 条"。

按 `(ability.guid, packetID)` 归并成"发动次数"后（只算诗人自己、只算直伤、不算自动攻击，三套语料各 20 份）：

| 语料 | 日志侧目标命中 | 归并成发动次数 | 差额 | `Missing` 里能被它解释的 |
|---|---|---|---|---|
| lindwurm | 5 407 | 5 249 | 158（2.92 %） | 250 里的 **63 %** |
| m1s | 7 517 | 6 935 | 582（7.74 %） | 690 里的 **84 %** |
| m2s | 8 094 | 6 668 | 1 426（17.62 %） | 1 757 里的 **81 %** |

**当时的结论是"三条修法都不低代价、本轮不动"。后来发现第 ① 条其实很便宜，已落地：**
`FidelityLogDamage` 加 `PacketId`（`FidelityLogEvents` 从事件的 `packetID` 填），`MatchDamage`
在进分母之前把同包号的多行折成一次发动，取**最早**那条的时刻（世界在提交那一刻结算，多目标
命中的第一条最接近它）。包号为 0（日志没给）的行**不折叠**——没有证据就不合并。

读数（三副本 `critical-mapping`）：

| 副本 | 折叠前 | 折叠后 |
|---|---|---|
| lindwurm | 4 883/5 133 = 95.1 % | **4 739/4 983 = 95.10 %** |
| m1s | 6 827/7 517 = 90.8 % | **6 629/6 947 = 95.42 %** |
| m2s | 6 337/8 094 = 78.3 % | **6 183/6 668 = 92.73 %** |

**分母变了、判据没变**（仍是 `Missing == 0`，仍是 100 %）：这是把两侧对齐成同一种计数单位，
不是放宽门槛。受门的 `dot-windows-main-target` 与 `casts.strict` **逐位未变**，三场 `gate=pass`。
折叠前的命中数仍然可读（`DamageMatch.TargetHits`），报告 detail 里会写
`counted per execution: <发动数> executions out of <命中数> log target hits`，差额即 AoE 多出来的那几条。

回归：`OneAoEPacketCountsAsOneExecutionAndItsExtraTargetsAreReportedApart`（同包三条折成一次、
`TargetHits` 仍记 4）、`RowsWithoutAPacketIdAreNeverFoldedTogether`（缺包号逐条各算）。
变异：把折叠条件改成"永不折叠"⇒ 第一条红；把两处 `packet != 0` 守卫都去掉 ⇒ 两条同时红。

教训：**在把两个计数相减之前，先确认它们数的是同一种东西**——把一侧按另一维度归并一次，
看差额有没有变（本节那三个百分比就是一次归并算出来的）。教训之二是：**"三条修法都不低代价"
这句话本身要验价**——第 ① 条实际只动了三个文件。

### 2026-10-30：proc 序号对齐到世界实际接受的提交

recall 缺口此前归因成"世界机制与记录不同"，探针给出的正解是**序号口径不同**：
`ProcScriptDeriver` 记的是"记录里第 `k` 发 GCD"，而世界只给**成功提交**的 GCD 推进
`_weaponUseCount`（`SimulatedCombatWorld.Action.cs` 只在成功路径 `++`）。重放每漏一发 GCD
（前提不满足、动画锁、目标不可选中），此后每个鹰眼序号就整体前移一位，辉煌箭再也对不上——
m1s 那 `276` 条"`7409` 前提不满足"正是它，而 `HawksEyeLookbackGcds = 12` 只吸收得了 1 位以内的错位。

现在的做法是**重放两遍**：第一遍用记录序号得到基线，再按"前 `k` 条记录 GCD 里世界接受了几发"
推一份新脚本重放，最多迭代 3 轮；每轮只有在接受数**增加**时才采纳，否则留上一轮那份。
这一层在 `FidelityFightRunner.AlignProcScript`，推导在
`ProcScriptDeriver.Derive(actions, acceptedPrefix)`（前缀长度必须是"记录 GCD 数 + 1"，
少一项会静默错位，所以当场抛）。

三副本的 recall 都涨了：84.9 → 86.9 → 94.7、86.9 → 88.8 → 94.1、80.6 → 82.0 → 91.1 %。**没有到 99 %，缺口仍未关上**——
剩下的是真机制差（`3558` 的诗心层数、`36975` 的充能节拍、Battle Voice 在动画锁内被拒）。

### 2026-10-30：鹰眼改成逐发通道（`3861` 308 → 539，recall 再 +1 点）

上两节都在调"序号怎么算"，而问题在**接口的键**：`HawksEyeAfterWeaponUse` 声明的是**全局武器技能
序号**，世界只给**成功提交**推进它，重放漏一发此后每个序号整体前移一位（`HawksEyeLookbackGcds = 12`
只吸收一格以内）。七次调判据的尝试（[negative-results.md](../ai-acr/negative-results.md) §19 / §19.1 /
§19.4 / §19.6）都绕不出这个坑。

换成**逐发键** `(动作 id, 这个动作自己的第几次成功提交)`（§23）：

- 世界侧 `SimulatedProcScript.HawksEyeAfterActionUse` + `SimulatedCombatWorld.Effects.ProcAllows`
  的逐发分支；声明了任一通道之后**不再回落概率采样**。
- 推导侧 `ProcScriptDeriver.DeriveHawksEyePerAction(actions, anchors, acceptedGcdIndices)`，锚点来自
  日志 `applybuff` 归因到紧跟其前的那一发 GCD（实测 946/946 段 gap ≤ 2 ms）。
- 序号按动作分开数，且只数 `canonical.Attempts` 里**被接受**的那些——与 `useOrdinal =
  _usedActionCounts[slot] + 1` 同口径。

三副本 `3861` 280/308/308 → **442/539/508**，`cast-recall` 94.7/94.1/91.1 → **95.4/95.4/92.4 %**，
`key-buffs` 734/926/871 → **896/1157/1071**。消融（逐发分支短路成 `if (false && …)`）逐位回到基线
⇒ 增益确认来自这条通道。**`3861` 仍未达标**（442/667、539/946、508/932）：数量已经对上（m1s
`log n=946 / world n=972`），差在 `missing=393 / extra=436` 与时长（`logDurationP50=2494` vs
`worldDurationP50=2623`），不是容量（20 份 parse 记录下来的 proc 源 GCD 有 2 760 发，日志新开区间只有 946 段）。

**顺带纠正一条错误归因**：`tools/AEAssist4.BardAI.Trainer/AGENTS.md` 里"日志时刻换算出的序号常落在
没有 proc 声明的动作上"是错的——946 段锚点按动作分布恰好是 `{16495×784, 3560×81, 7406×32,
25783×28, 7407×21}`，正是满级全部五个 `Proc: HawksEye` 声明源，一个都不在外面。

回归测试：`FidelityGateTests.TheHawksEyeSeamCountsEachActionOnItsOwnAndHonoursTheAcceptedSubset`
（变异成 `var ordinal = nextGcd;` 报 `Expected: [1, 2, 3] / Actual: [1, 3, 5]`）与
`TheProcScriptPrefersThePerActionSeamAndFallsBackToTheOrdinalSeam`。

### 2026-10-30：oGCD 的排队等待不该看 GCD 剩余（recall +8 点）

上一步把 proc 序号对齐之后，`reasons` 里最大的一类仍是「`3558` 当前不就绪」和
「`36975` 当前不就绪」。插探针（`CHARGE_PROBE=1` 打在 `DirectWorldReplay` 的失败分支）看到的是：

```
[charge] id=3558  t=54415 cd=25  charges=0/1 gcd=1684 anim=0 why=动作 3558 当前不就绪
[charge] id=36975 t=59220 cd=3410 charges=0/3 gcd=1867 anim=0 why=动作 36975 当前不就绪
```

`3558` 自己的复唱只剩 **25 ms**，却被判成"不就绪"。原因是重放器的排队重试对两条 lane 用了同一个
等待量 `max(剩余 GCD, 自己的复唱)`，而 oGCD 本来就是**插在 GCD 中间**打的：`max(1684, 25)` 越过
500 ms 的重排队上限，整发直接放弃。这类失败的症状不是"打不出去"，而是"打出去了但晚了半秒"，
所以在报告里只表现为"没在 100 ms 内对上"，看不出是被自己的等待量挡掉的。

修法是分 lane 取等待量：GCD 仍等 `max(剩余 GCD, 复唱)`，oGCD 等 `max(动画锁, 复唱)`。
动画锁没有一起放宽（有测试钉住：600 ms 的锁仍然要等满），否则重放会允许真机做不到的连打。

三副本的 recall 因此从 86.9 / 88.8 / 82.0 % 涨到 **94.7 / 94.0 / 91.1 %**，`buff-battle-voice`
在 lindwurm 与 m1s 转 PASS。**这不是"调宽容差把分凑上来"**：等待量仍然受 500 ms 上限约束，改的只是
"等谁"，而 oGCD 天生不受 GCD 全锁。三条测试在 `test/AEAssist4.CombatRoutine.Fidelity/DirectWorldReplayTests.cs`，
把这条规则、它的反面（GCD 仍要等）和动画锁的边界各钉一条；把等待量改回共用 GCD 剩余，前两条同时红。

### 2026-10-30：`critical-mapping` 从 `UNTESTED` 转为实测

这一项此前恒 `UNTESTED`，分母写 0，理由记的是"只对账 cast"。实际原因更具体：**两处都没记**。

- **世界侧**：`DiagnosticDamageEvent` 只在 `isDot` 分支被写入，直伤一次都不进诊断账。于是"世界打了这一发直伤吗"在报告里无从回答。
- **日志侧**：`FidelityLogEvents` 的 `case "damage"` 只把 DoT 跳收进 `dotTicks`，其余 `damage` 事件直接丢掉。

两处补上之后这一项有了真正的分母（三副本 5 133 / 7 517 / 8 094 条直伤事件）。

**配对必须锚到 cast，不能比 `damage.timestamp`。** 日志的伤害事件比产生它的 `cast` 晚一个服务器结算节拍，
实测 60 发的中位约 1 000 ms、范围 533–1 955 ms（`applybuff` 的 −624 ms 是同一类延迟）。
拿 `damage.timestamp` 直接比世界的提交时刻，会把**每一发**都判成没对上——本轮第一次读数 `56/7517` 就是这个假象。
现在的做法是先把日志事件锚到"同一动作 id 在它之前 2 000 ms 内的最近一发 cast"（`DamageAnchorMs`），
再在 100 ms 窗内（`DamageWindowMs`，独立于 cast 的窗口常量）配世界的同动作事件。

**排除名单是显式的，逐条点名。** 世界不建模的两类不进分母，但必须在 detail 里写出来：

- **自动攻击**（`guid 8`，三副本每场 3 516 发）：世界没有这个动作，它由平A节拍产生。
- **药**（状态 49）：重放只投递 `gcd`/`ogcd` 行，道具行永远不会提交。

写成 `excluded: none` 等于把实测存在的排除项说没了——本轮踩过一次，现在有测试钉住这一行不许出现。

**分母是伤害事件，不是施法次数——AoE 一发会记多行。** `FidelityLogDamage` 不带目标
（`FidelityLogData.cs:143` 写明"后者已经是 cast 那本账的事"），所以一发命中三个目标的 AoE
在分母里算三条。实测 `117`（rain-of-death）：某份 parse 里 **10 次施法 / 22 个伤害事件 /
3 个不同目标**，于是 m1s 的 `117` 行读作 114/300、m2s 读作 347/849——分母比复唱允许的施法数
大出好几倍是**这条口径的必然结果**，不是世界少打了。判据要的是"世界有没有打出日志打出的每一发直伤"，
按伤害事件计数才对得上；把它换成按施法计数会让每发 AoE 都变成一发，与 `cast-recall` 重复记同一件事。
所以看 `117` 这类 AoE 行时，分子分母都要除以"这一发实际命中的目标数"再与复唱上限比。

**`gaugeupdate` 这一维无法从事件判定归属。** 全部语料 7 298 条 `gaugeupdate` 的 `sourceID` 都是 `null`，
且一份战斗里只出现一个 `gaugeID`。"这个 gauge 是不是诗人的"没有判据，所以它不在这一项的分母里，
也不假装测过。

### 2026-10-30：读取器范围与棘轮分母分家

`FidelityLogData` 原先只有一份 `ModelledBuffStatuses = [141, 2216, 2217, 2218]`，它同时充当三件事：
日志侧读取器的白名单、世界侧区间过滤的判据、以及认证项的"已进门"集合。三者合成一份的直接后果是
"日志里明明有、却说日志里没有"。现在拆成三份：

| 名字 | 谁读 | 变了会怎样 |
|---|---|---|
| `GateBuffStatuses` | 回归棘轮（`gate` 列的 `buff` 分子/分母只取 141 那一行） | **冻结**。分母一改，`config/fidelity-thresholds.json` 的历史阈值立刻不可比，读数暴跌看起来和"退步"一模一样 |
| `CertifiedBuffStatuses` | 日志侧读取器 + 世界侧过滤 + 认证的 `key-buffs-beyond-141` | 逐条从技能表推（`AppliedStatuses` 且 `Side == Self`），不抄 id 表；扩它就是扩认证范围 |
| `ExcludedBuffStatuses` | 认证项的 detail | 只有强化药 49。它是道具，重放不投递道具施法，**日志侧读取器也不收它**，所以"没读"不是"真机上没吃药"——detail 里必须这么写 |

实测证据：把 `IsModelledBuff` 从硬编码 4 个改成读 `CertifiedBuffStatuses` 之后，141 / 2216 / 2217 / 2218
的读数**一字未变**（`89/100`、`14/16`、`9/14`、`13/14`），说明扩展到别的状态没有污染棘轮那几个；
同时 125 / 128 / 2692 / 2964 / 3861 / 3862 / 3863 从 `0/0` 变成有真实分母。

### 四态的语义

- `PASS`：分母非空且达标。
- `FAIL`：分母非空且未达标。
- `UNTESTED`：这一轮**量不出来**（分母为 0，或该维度尚未接线）。它不是"没通过"，也不是"通过"——**任何 `UNTESTED` 都让整场认证不成立**（`certifies=false`）。
- `NOT-APPLICABLE`：该副本里这一维度**结构上不存在**。必须写明结构理由，否则它就是"没做也算过"的后门。

分母为 0 时 `measured` 写 `null` 而**不是 0**：0 会被读成"一个都没对上"。`verdict` 在有 `UNTESTED` 时优先报 `untested`，否则有 `FAIL` 报 `fail`，全 PASS 才 `pass`。

认证门**不并进 `gate`**：一次认证没过不该让 CI 每次都红，但它也不许被 gate 的 `pass` 顶替。

**`dot-all-targets` 与这条原则不冲突，它不进 `gate` 是因为另一条理由**（2026-11-01 裁定）：它读的是
**同一批窗口换一个分母**，而 `gate` 的三条读的是各自的判据；把它一起放进 `gate` 会让同一件事被计两次，
却不会让任何一场的结论变严——三份副本按机械规则算出来的阈值（0.82 / 0.78 / 0.63）全都低于当前实测
（100.0 / 82.38 / 73.19 %），进门只是把"两条口径都在看"写死，不改变任何现有判决。要让它进门，得先回答
"当一个窗口在主目标口径里过、在全目标口径里不过时，这一场算不算通过"——那是口径裁定，不是配置改动。
在那之前它保持实测项（`FAIL` 如实报出），并随报告一起发布。

## 未测 / 不许抬 `deployable` 的项

> **历史记录提示（2026-11-23）**：下面 §59/§60 那半「记最近到期状态 + `RefreshOnlyGraceMs = 1_900` 宽限」的修法，已在 S1 状态落地换代里**同包删除**（`SimulatedCombatWorld` 改用 `StatusLand` 因果落地，见 `docs/combat-routine-simulator-fixtures.md` 与 `acr/docs/ai-acr/negative-results.md`「S7 状态落地换代」）；本节的判据、读数与 "已修五半" 的过程都是 2026-11-01 当时的历史记录，保留数值、不按今天的树重算，也不与换代后的 Fidelity 读数并排比。换代后 Fidelity 仍 291/291 全过、`fidelity-thresholds.json` 未变。

- **量谱 / 诗心**：v2 日志没有 gauge 事件，需要真机 `WORLD` 探针（`docs/world-probe.md`）；本轮**未测**。
- **DoT 窗口的剩余缺口（已修五半）**：`dot-windows-main-target` 从 73.7 / 86.0 / 74.2 % 涨到
  **100.0 / 92.1 / 83.6 %**（判据 95 %），仍未达标。前两次修复各自 +5 点左右；
  **2026-11-01 的第三次（小怪落点）把 m1s 从 91.3 % 压到 90.2 %**，而后**第二 boss 落点默认开**（§59）
  又让 m2s 从 74.6 % 变成 70.4 %（§60 抬到 75.8 %、§64 再抬到 **83.6 %**，见本条末）——
  它们都不是涨点数的修复，而是把"本属于小怪 / 另一个 boss 的 DoT 施加不再被合并到主目标"这件判据违反修掉
  （见 `docs/ai-acr/negative-results.md` §48 / §49 / §59）。m1s 那 0.9 点**是原来白送的分**：`party` 桶里
  79 条 Coffinmaker（`subType=NPC`）的小怪 DoT 施加此前一直在给主目标续 DoT，摘掉之后主目标的
  `worldTicks` 从 5 992 掉到 5 913、`coverageShortfall` 24 → 30；m2s 那 4.2 点同理，是 371 发本属于
  第二个 boss 的施加（主目标 `worldTicks` 4 982 → 4 651）。两处代价都由门槛的机械规则吸收
  （m2s `dot` 棘轮 0.726 → 0.684），**不是放宽**。
  **第四次（§60，2026-11-01）是把"时间轴声明的不可选中段里 DoT 不跳"补进世界**：`SimulatedCombatWorld.AdvanceStatuses`
  原来只跳过"目标这一侧不存在"，不跳过 `FightSchedule` 声明的整段 untargetable，于是 lindwurm 的
  `[209900,221500)` 与 m2s 的 `[106000,117600)` 里世界照常每 3 秒一跳、日志一跳都没有。补上之后
  lindwurm 84.4 → **92.9 %**、m2s 70.4 → **75.8 %**、全目标 55.70 → **67.32 %**，而 `logTicks` 与
  `casts.strict` 三场逐位未变（分母没被改小）。这条判据的日志侧证据：lindwurm 42 份 parse 的 8 661 条诗人
  DoT 跳里 **0 条**落在声明窗口内、m2s 21 份的 9 420 条里 16 条（0.17 %），且 lindwurm 42 份全部在窗口附近
  有 `targetable=0` 的 `targetabilityupdate`。详见 `docs/ai-acr/negative-results.md` §60（含我先把这条
  判成假修复、再用一个**跨语料统计错误**作依据撤回、最后按语料分组重算判回真修复的完整来回）。
  修掉的第一半：负 delta 的窗口里绝大多数是**整段战斗后段没有世界跳**，不是零散错拍——20 份 parse 里
  18 份的 `maxWorld` 与 `maxLog` 相差不到 100 ms，另有 2 份的世界 DoT 跳**提前终止**
  （`fQrtxmF2LpcKJYPj-f4` 世界停在 381 745 ms、日志到 519 717 ms，差 138 s；
  `7BynagtfKYNpbc8D-f11` 停在 425 139 ms、日志到 506 136 ms，差 81 s）。
  机制在边界上：世界的 DoT 从**施加时刻**起算 `DotDurationMs = 45 000`，而日志里 DoT 的起边比产生它的
  `cast` 晚——新鲜 `applydebuff` 的实测滞后是 **1 241–1 332 ms**（262 对 7406/7407 样本，p50 = 1 292 ms，
  服务器结算节拍，与 `damage` 的 533–1955 ms 同类）；`refreshdebuff` 的滞后更短（失败样例里 623 ms）。
  两者合起来的效果是**世界总比日志早到期**：失败样例里世界 382 149 ms 到期、日志 382 759 ms 才移除，早 610 ms。
  `Iron Jaws` 的两条 DoT 带 `RefreshOnly: true`（官方词条是"已有的续、没有的不铺"，`acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs:139`），
  一旦那一发 3560 落在"世界已到期、日志还没到期"的那段缝里，它既不铺也不续——此后整个战斗的
  DoT 都没有了，而重放里没有人补（`Iron Jaws` 是唯一的续法）。实测该形态：`fQrtxmF2LpcKJYPj-f4` 的世界
  DoT 到期于 382 149 ms、日志 `removedebuff` 在 382 759 ms，而日志的 3560 落在 **382 359 ms**——
  正好在两者之间那 610 ms 的缝里。
  **第五次（§64，2026-11-01）是重排队等不到锁。** `DirectWorldReplay` 的 GCD 分支
  `wait = max(剩余 GCD, 自己的复唱)` **不含动画锁**：两者都读 0、只有前一个动作的锁没还完时
  `wait` 是 0，`wait is > 0 and <= 500` 不成立 ⇒ 这一发一次重试都没有。对 `RefreshOnly` 的
  Iron Jaws 这是一次就断整场。实测 lindwurm 20 份 parse 里 `107 915` 那一发（`lock=197`、`gcd=0`、
  `cd=0`）让 boss=24 的 DoT 在 `110 519` 到期后再也没续上，此后 6 发 Iron Jaws 全部空转。
  修法只补"`wait` 本来就是 0"且动作**会挂 DoT**的情形（`AppliesDot` 直扫技能表，不抄 id），
  读数 92.9 → **100.0 %**（lindwurm）、90.2 → **92.1 %**、75.8 → **83.6 %**，全目标
  67.32 → **73.19 %**；代价是 `casts.strict` 各掉 0.6 / 0.1 / 0.8 个点（重排队推着世界时钟走）。
  范围只取 DoT 施法：不限动作的版本 DoT 逐位相同、cast 更低（94.5 / 95.7 / 90.5 %），
  把锁一律并进 `Max` 则 cast 掉到 93.8 / 95.1 / 89.4 %。详见 `docs/ai-acr/negative-results.md` §64。
  **剩下的一半（§65，2026-11-01）登记为"重放结构表达不了"，不再按缺陷修。** m1s 22 条、m2s 70 条
  失败窗口**全部是 `coverage-excess`**（世界跳满、日志提前停）：m2s 21 份缓存的 9 420 条诗人 DoT 跳里
  落在**该目标自己** `targetable=0` 区间的只有 **3 条（0.03 %）**，而相邻跳间隔 > 6 秒的 426 个空档里有
  **309 个（72.5 %）** 含"该 actor 单独离场"——日志是双 boss 交替在场、诗人一直在打还站着的那个。
  重放侧 `TrainingWorld.Entities` 铺的全是静态实体、一个时间轴目标都没有，`FightSchedule` 又只有全局
  `segments`（语义是"整段战斗的敌人一律选不中"），世界没有"两个 boss 轮流当主目标"这个概念。
  两条捷径都否掉：写进全局 `segments` 会让另一个 boss 一起哑（给 m1s 补一段全局 `untargetable` 让
  `cast` 掉 538 发、`dot` 一分不涨），按 parse 喂"主目标离场区间"等于让被测口径独享一份别的口径
  看不见的输入（与 §48 否掉排除表同一条理由）。详见 `docs/ai-acr/negative-results.md` §65。
  **修法**：`SimulatedCombatWorld` 记下"最近一次到期移除的状态 id / 目标 / 时刻"（`_expiredStatusIds`
  等三张表，`AdvanceStatuses` 里写），`ShouldApplyStatus` 的 `RefreshOnly` 分支在这条状态**刚刚到期**
  且距移除不超过 `RefreshOnlyGraceMs = 1_900` 时也判"挂着"。1900 ms 取自实测结算延迟的上界，且小于
  一个 GCD 的 2.5 s，所以同一发 GCD 的窗口里最多命中一次。
  **这不放宽 DoT 存在性判据**：这一格只在"状态真的挂过并到期"时写，
  从来没挂过的 DoT 仍然判 false。语料也支持这个形状——31 份 parse 里 Iron Jaws 共 383 发，
  在 DoT 挂着时打 374 发（`applydebuff` 11 / `refreshdebuff` 363），真正缺失时只有 9 发（`applydebuff` 2 /
  `refreshdebuff` 6）。也就是说"落进缝里"绝大多数是**结算延迟造成的假缺失**，不是真机语义。
  **修掉的第二半：宽限必须是多格**。1200 与 1201 由**同一个技能**同时施加（7406 铺 1200、7407 铺 1201，
  `Iron Jaws` 同时续两条），所以两条的 45 秒也在同一刻到点、在**同一趟** `AdvanceStatuses` 里先后移除。
  宽限只留一格时，后移除的那条把先移除的那条覆盖掉，先移除的那条此后永远拿不到宽限。症状很偏：
  两条 DoT 的窗口数一模一样（lindwurm 各 205），世界侧跳数却差 20 %——1200 是 2384 / 1201 是 1955，
  失败分布也全偏在 1201（`coverageShortfall` 9 vs 45）。改成按 (目标, 状态) 去重追加之后，
  lindwurm 的 1201 从 1955 回到 2268、两条的 `coverageShortfall` 从 9/45 收到 9/20，
  `dot-windows-main-target` 324 → **346**（79.0 → 84.4 %），m1s 475 → **484**（89.6 → 91.3 %）。
  回归测试 `test/AEAssist4.CombatRoutine.Tests/Bard/B1aSemanticsTests.cs` 的
  `BothDotsThatExpiredInTheSameStepAreStillRefreshable` 钉这个形状（把 `RecordExpiredStatus` 变异成
  永远只留一格 ⇒ 它单条红）。
  m2s 当时停在 74.2 % 且不归这条机制：它的 `world/log ticks` 已是 105.3 %（世界比日志多跳），
  51.2 % 的窗口算 off-target，归 `dot-all-targets`。（§59 / §60 之后这条读数变了：`world/log`
  是 4 505/4 720 = 95.4 %、主目标率 75.8 %，见本条末。）
  测试 `B1aSemanticsTests.IronJawsStillRefreshesADotThatOnlyJustExpiredButNeverInventsOne` 两个方向都钉：
  宽限改成 0 ⇒ 红（续不上）；`RefreshOnly` 整个短路 ⇒ 红（凭空铺出来）。
  **剩下的缺口**：m2s 当时停在 74.2 %，而它的 `world/log ticks` 是 `105.3 %`（世界比日志**多**跳）——
  那是**多目标**口径（`coverage on-target 426/873`，51.2 % 的窗口被算成 off-target），归 `dot-all-targets`，
  不是这条单目标机制能修的。m1s 当时停在 91.3 % 的两种形状（`tickCountDelta` 两端各一撮：`−15..−7` 与 `+9..+14`）
  也查过并撤回了一种改法：27 份 parse 确实共享一段 Boss 离场（交集 `[68807, 113652]`，长 44 845 ms，
  全语料 19 265 条 DoT 跳落在其中 **0 条**，与 m2s 的 6.64 % 相反），但给它补全局 `untargetable` 段会让
  **cast recall 7349 → 6811（−538 发）** 而 dot 一分不涨（484/530 → 484/530）——那 44.8 秒里诗人打了
  8 346 发（占 7.05 %）在 add 上，全局段把 add 一起关掉了；要表达得用逐目标的 `SpawnMs` / `DespawnMs`。
  `m1s.json` 的 `segments: []` 因此不是漏填：`evidence` 的判据是"连续 GCD 空档"，而 Boss 离场期间没有空档
  （[negative-results.md](../ai-acr/negative-results.md) §22）。
- **多目标**：副 boss / add 的 DoT 窗口仍被排除在 `dot-windows-main-target` 之外、按副本计量，B6 **不认证**多目标 DoT，归属 C1/C2 的轴与后续的目标化重放。R1.4 把它登记为 `dot-all-targets` 的 `UNTESTED`（有窗时）或 `NOT-APPLICABLE`（无窗时）。
  但**"重放表达不了"这半句已经过期**（2026-11-01）：世界侧现在有三个敌对落点——主目标、第二 boss
  （`TrainingWorld.SecondaryTargetObjectId = 8`，精确路由 `Target == "boss2"`，**默认开**，`SECOND_TARGET=0` 才关）、
  小怪（`AddTargetObjectIds = 9/10/11`，**默认开**，按 `ActionRow.ActorTarget` 逐 actor 路由）。
  **2026-11-01 再进一步：这一项已经从 `UNTESTED` 变成实测项。** 它有分母有命中（`dot.allTargets`：
  92.9 / 80.75 / 67.32 %（§60 之后）→ **100.0 / 82.38 / 73.19 %**（§64 之后），lindwurm 因此由 FAIL 转 **PASS**，另两个副本仍 **FAIL**——
  比 `UNTESTED` 难看，但那才是真实位置：`UNTESTED` 读起来像"没测"，而实际是"测了，差距 4–22 个点"。
  `FidelityCertificationBuilder.DotAllTargets` 读 `measurement.DotAll` 的分子分母（**不借门那一份**），只在分母为 0 时才退回 `UNTESTED` / `NOT-APPLICABLE`。
  回归 `test/AEAssist4.CombatRoutine.Fidelity/FidelityCertificationBuilderTests.cs` 三条：原有一条改写（分母为 0 时的
  理由）+ `DotAllTargetsReadsTheAllTargetNumbersNotTheGatesOwn`（两个口径刻意不同，判用的是哪一份）+
  `TheAllTargetDenominatorNeverShrinksBelowTheMainTargetOne`（结构不变量）。变异（改读门的分母）⇒ 单条红。
  见 [negative-results.md](../ai-acr/negative-results.md) §39 / §48 / §49 / §52 / §54 / §55。
- **全目标口径已经有了独立读数（2026-11-01，§52）**：`dot.allTargets` 与门读的 `dot` 并列存在。
  同一份世界、同一批跳，只把"重放能表达的每个目标"计入门——主目标 + 第二 boss（默认开）+ **每份 parse
  里窗口最多的前三个小怪 actor**（三个落点，2026-11-01 起，§54）。读数 **100.0 / 82.38 / 73.19 %**（判据 95 %，仍 FAIL）。
  三件事必须在同一段里说清：
  1. **门的读数被改过三次（2026-11-01）**：先是第二落点默认开（§59）把 `dot-windows-main-target` 从
     84.4 / 90.2 / **74.6 %** 变成 84.4 / 90.2 / **70.4 %**——m2s 掉的 4.2 个点**不是世界变差**，是它不再把
     另一个 boss 的 DoT 施加白送给主目标（20 份 parse 里 371 发）；主目标 `worldTicks` 4 982 → 4 651。
    m2s 的 `dot` 阈值按同一条机械规则重定到 **0.684**（见「首轮重定」末）。然后 §60 把"时间轴声明的
    不可选中段里 DoT 不跳"补进世界，三场变成 **92.9 / 90.2 / 75.8 %**（全目标 92.9 / 80.75 / 67.32 %），
    这次是**涨**，阈值一个都不动（见「第三次」）。最后 §64 让"只被动画锁挡住的 DoT 施法"也重排队，
    三场再抬到 **100.0 / 92.1 / 83.6 %**（全目标 100.0 / 82.38 / 73.19 %），阈值仍然一个不动。把一个长期受门的指标
    换分母或换结算口径而不改名，读数会看起来"退步"或"进步"，实际只是换了口径（§39 的教训）。
  2. **小怪落点是三格不是一格**（2026-11-01，§54）：`TrainingWorld.AddTargetObjectIds = [9, 10, 11]`。
     60 份 parse 的小怪 DoT 窗口按 actor 集中度是 `top1=83.6 % / top2=96.7 % / top3=100 %`，而 actor
     数分布 `0:20 / 1:33 / 2:4 / 3:3` **没有 4 个的 parse** ⇒ 三格是这批语料的上确界。分配依据是
     `ActionRow.ActorTarget`（原始日志 actor id，同批新增的列），表外的 actor 落第 0 格并如实计入残差。
     **m1s 的率从 83.5 % 掉到 80.75 % 是修好**：分母 589 → 613（+24 个此前根本不在读数里的窗口），
     分子 492 → 495，残差 25 → 0——看见之后只有 3 个通过、21 个失败。
  3. **第二落点默认开之后 m2s 的残差归零**：`dot.allTargets` 从 `n=490 / off=383 / 65.3 %` 变成
     `n=869 / off=0 / 55.70 %`（§64 之后同分母 636/869 = 73.19 %）——"能表达的全计入门"的完整形态就是这个，
     第一次读数里的率下降是因为那 383 个此前不计的窗口**大部分没通过**。`SECOND_TARGET=0` 可以退回
     单落点口径做 A/B。
  回归：`FidelityGateTests` 的 `DotWindowsOnAddsAreReportedSeparatelyAndExcludedFromTheGate`
  追加两条（同一批窗口给 `addTargetId` 之后进分母，但 `Passed` 不涨、`CoverageDeficit` 为 1——
  **计进分母 ≠ 复现了**），新增 `AnAddTargetOnlyCountsWindowsOnThatExactActor`；`AddTargetTests` 新增
  `ThreeAddActorsLandInThreeDistinctSlots` 与 `AnActorOutsideTheTableFallsBackToTheFirstSlotAndBossCastsStayOnTheBoss`。
  变异（关掉 `onAdd` 判据）两条同时红；变异（关掉 actor 路由）`ThreeAddActorsLandInThreeDistinctSlots` 单条红。
  报告 schema 快照同步加了 `dot.allTargets` 的字段集。
- **damage**：不判门（口径待定）。
- **队友 buff 相位**：属于环境（C3），不是本闸的口径。
- **141 之外的自身 buff**：世界建模 10 个自身状态（125 / 128 / 2692 / 2964 / 3861 / 3862 / 3863 + 三首歌
  2216 / 2217 / 2218）。R1.4 起日志侧读取器覆盖**全部**这些状态，认证的 `key-buffs-beyond-141` 因此从
  `UNTESTED` 变成实测，读数 75.4 / 69.9 / 67.1 %（判据 95 %）——**这是真读数，不是口径错**。
  主力缺口是鹰眼 3861（m1s `539/946`，`missing=393` / `extra=436`）与爆破箭就绪 2692（m1s `91/165`，
  `missing=73` / `extra=1`，但 `logDurP50=2496` 与 `worldDurP50=2497` 几乎相同）。
  药 49 由 `ExcludedBuffStatuses` 显式排除并写进 detail（道具施法不在重放路径里）。
  两者是**不同**的病，别混成一条：
  - `3861` 的病**不是时长**（早先那版"世界区间恰好是日志的两倍长"是同一条记录被重复施加造成的
    假象，见下文）：起点与时长都对得好的那些区间有 536 段，差的是**哪一发该给鹰眼**。
    **根因是发放通道的键**：`HawksEyeAfterWeaponUse` 按全局武器技能序号声明，而世界只给**成功提交**
    推进它——重放漏一发，此后每个序号整体前移一位。**已换成逐发键**
    `(动作 id, 该动作自己的第几次成功提交)`（[negative-results.md](../ai-acr/negative-results.md) §23），
    `3861` 308 → **539**，三副本 cast-recall 一并从 94.7/94.1/91.1 涨到 **95.4/95.4/92.4 %**。
    **"改用日志 `applybuff` 起边换算序号"这条路仍然不成立**（§19 / §19.4）：两版都把 `7409`
    未匹配从 150 推到 317/328。区别在于：那不成立的原因**不是**"日志时刻常落在没有 proc 声明的动作上"
    （那句是错的：946 段锚点按动作分布恰好是满级全部五个 `Proc: HawksEye` 声明源，一个都不在外面），
    而是"换算出来的**序号**会被漏发带偏"。**换键避开了这个问题，换锚点没有。**
    **窗口宽度同样不是杠杆**（§19.1 的四个读数）：关掉回看窗口 recall 掉到 91.5 %、`7409` 未匹配涨到 335；
    只补最近的 proc 源 93.1 %；现行 12 格 94.0 %；放宽到 24 格能拿到 94.3 %，但 `3861` 的区间准确率
    同时从 32.5 % 掉到 30.1 %（world 区间 850 → 873）。**这是拿区间保真换 recall**，正是"多给鹰眼不是修法"
    所禁止的方向，所以停在 12。
  - `2692` 是**供给**病：时长完全对得上（2 496 vs 2 497），缺的是世界压根没挂上（`missing=73`、
    `extra=1`）。它由 `16496`（绝峰箭）在 `SoulVoice ≥ 80` 时授予，而 `castGauge` 是**动作落下之前**那份
    快照（`SimulatedCombatWorld.Action.cs:208`），扣 -100 在后面，所以判据本身没错位。
    决定性读数是配对关系：`reference-101` 里 `16496` 与 `25784` **各 165 发**，日志侧 `2692` 也正好
    **165 次**施加——真机上是严格 1:1（每发绝峰箭都给、下一发爆破箭吃掉），也就是玩家只在
    `SoulVoice ≥ 80` 时才打绝峰箭。世界侧只挂上 **92** 次 ⇒ 有 73 发绝峰箭落下时世界的 `SoulVoice < 80`。
    灵魂之声跟着**诗心**走（每次诗心 +5，`BardGaugeFacts.ProcPermille = 800`）。
    **探针实测（已恢复）**：在 `DirectWorldReplay` 的 `TryUseAction` 之后记 `(report, fight, ok, svBefore)`，
    `FidelityFightRunner` 在 canonical run 之后按 `parse.ReportId` / `FightId` 过滤计数，得到
    `apexTemplate=165 accepted=107 acceptedSv80Plus=69 rejected=58`——世界只接住了 **107/165** 发绝峰箭，
    其中只有 **69** 发是在 `SoulVoice ≥ 80` 时打出的（应各给一次 2692），而世界实际挂上 **92** 次。
    两件事同时成立：① 58 发绝峰箭被"当前不就绪"拒掉（GCD / 动画锁，不是资源），这直接吃掉 recall；
    ② `69 < 92` 说明还有别的授予路径（同刻旧状态未清、或挂上后被紧接着的 `25784` 立刻吃掉）。
    **探针汇总必须按单次 run 计数**——`FidelityFightRunner` 每份 parse 会跑多次 `DirectWorldReplay.Run`
    （canonical + `AlignProcScript` 最多 3 轮 + direct），用 `Sort-Object -Unique` 去重会得到 523/525
    这种被污染的读数（正确是 165 发模板）。
    所以这条缺口的根是**两个**：绝峰箭本身有 58 发没打出去，且诗心节奏让 `SoulVoice ≥ 80` 的命中率只有 69/107。
  这两条也是 recall 与 `critical-mapping` 的主因之一（m1s `reasons` 里 `7409` 有 142 条"前提不满足：
  身上有状态 3861 或 128"、`25784` 有 74 条"前提不满足：身上有状态 2692"）。**注意 `reasons` 只说方向，
  不是读数**：`cast-recall` 的分母是日志里那 7 813 发，世界自己拒掉的发数不进分母。
  鹰眼的**产出**比率语料实测吻合：14 份 parse 里 `BurstShot` 1 362 发对应 `Hawk's Eye` 637 次施加
  = **0.468**，与世界声明的 `ProcPermille: 350`（0.35）同量级、略高（鹰眼还会被其他 proc 源挂上）。
  ⇒ **产出不是问题，消耗也不是**（探针已证 `removed == removedByRefulgent`）。剩下的偏差在
  "重放打出的那发辉煌箭，日志里那一发到底有没有触发鹰眼"这条**逐发归属**上——修它要拿日志的
  `applybuff` 时刻去锚定世界该在哪一发给 proc，而不是改 `30_000` 这个常量（那会把窗口外合法的那部分
  一起砍掉）。这一条留给 R1.4 的下一轮，本轮只把读数与证伪结论落盘。
- **critical mapping 的 gauge 维度**：`gaugeupdate` 的 `sourceID` 全语料都是 `null`，且一份战斗只有一个
  `gaugeID`，"是不是诗人的"没有判据。它不在分母里，也没有对应的读取与匹配——这一条依然不成立，
  但不影响 `critical-mapping` 已经有实测读数（药与自动攻击由 detail 显式排除，直伤已对账）。

## 重定流程（下一次）

1. 先修测量臂或世界，再重跑 `--report-only` 两遍（逐字节相同）。
2. 用同一规则重算阈值；只许在**残差已归因**的口径上重定，不许把未归因的残差算成新常态。
3. 同一次改动里更新本文件与 `config/fidelity-thresholds.json`；只改表 = 不成立。
