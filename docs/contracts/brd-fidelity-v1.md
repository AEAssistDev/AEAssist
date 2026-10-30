> 回答什么问题 / 读者 / 不回答什么：回答 B6 事件级保真度的**机读形状**——报告 schema、四个口径的精确定义、阈值文件与重定规则、首轮重定的读数与残差归因；读者是改保真度测量、重定阈值、判断「世界能不能拿来训练」的人。不回答世界怎么跑（见 [combat-simulation-dynamics](../../openspec/specs/combat-simulation-dynamics/spec.md) 与 `test/AEAssist4.Simulation/`）、不回答 KPI 口径（见 [brd-kpi-v1.md](brd-kpi-v1.md)）、不回答读数的叙述版（见 [ai-acr/readings.md](../ai-acr/readings.md)）、不回答负结果（见 [ai-acr/negative-results.md](../ai-acr/negative-results.md) §13）。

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

**这组数字是棘轮，不是保真度证书**：它保证「不比首次采集更差」，不保证「世界逐事件复现日志」。残差逐条归因如下；`deployable` 不能拿未归因的残差抬。

### 残差归因（哪些不是世界错、哪些是）

| 残差 | 量 | 归因 | 归属 |
|---|---|---|---|
| cast 未匹配 | lindwurm 894 / m1s 1 027 / m2s 1 473 | 拒绝集中在 `7409`（前提 3861/128 或 3666 不在场）、`36975`、`3558`、`16495`「当前不就绪」；有一类是 Battle Voice 在动画锁内被拒（>500 ms，队列吃不下）。那一格里的 `3666` 是**已删的旧 id 残留**：全仓 `*.cs` 只有 `Top20EnvironmentEvidence.cs:58` 提到 3666 且那是道具 id（爆发药），不是状态 id；世界的 `3861`/`128` 前提里没有 3666。**`7409` 那一类在 2026-10-30 被探针定性为 proc 序号对不上**：把鹰眼下发改成"每发武器技能都给"（`ProcScriptDeriver` 的临时探针，已恢复），m1s recall 从 86.9 % 升到 89.9 % 且该一类失配整类消失；反向关掉 500 ms requeue 则掉到 78.4 %。记录侧序号数"记录里第几发 GCD"，世界只给**成功提交**的 GCD 推进 `_weaponUseCount`，漏一发就整体差一位，`HawksEyeLookbackGcds = 12` 的回看只能吸收 1 位以内的错位 | 重放臂的 GCD 时序保真（不是世界机制错）+ 重放单目标假设 |
| DoT 窗口未过 | lindwurm 131 / m1s 79 / m2s 108 | 多数是刷新链断（前置 DoT 过期后 `RefreshOnly` 不能补）与 DoT 相位；m2s 另有**副 boss / add 的 DoT**（447 窗口 / 4 696 跳，占全部窗口的 51.2 %）被排除，因为重放只锁主目标 | 世界 + 测量臂（单目标） |
| 世界多跳 | m2s 全局召回 116 % | 世界在主目标身上继续跳，日志的目标此刻切到副 boss / 离场；`dotExtraTicks` 里 untargetable/dead/after-removal 只解释 8/0/0 | 测量臂（单目标） |
| buff 缺失 | lindwurm 12 / m1s 6 / m2s 16（141） | 同 cast：Battle Voice 的施法被拒，世界没有区间 | 世界时序 |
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

### 时间偏移（§4.4 ②⑥）

`MatchWithOffset` 只接受**一个全局偏移**，API 里没有逐 parse 搜最有利偏移的形状。没有 calibration 拟合时不施加任何偏移，只用可观测的 t=0 对齐——这是 §4.4 ⑥ 允许的形态，因此 `time-offset-policy` 报 `NOT-APPLICABLE` 而不是 `UNTESTED`。

### 八项认证维度

顺序即契约（JSON `items[]` 的数组顺序）：

| key | 判据 | 分母 | 现状 |
|---|---|---|---|
| `cast-recall` | 99 % | `casts.strict.logTotal` | FAIL（三副本 95.3 / 95.4 / 92.4 %） |
| `cast-precision` | 99 % | `casts.strict.worldTotal` | FAIL（91.7 / 98.1 / 95.7 %；m1s 差 0.9 点） |
| `dot-windows-main-target` | 95 % | 主目标 DoT 窗口 | FAIL（84.4 / 91.3 / 74.2 %） |
| `dot-all-targets` | 95 % | 非主目标窗口 | 有窗即 `UNTESTED`（重放锁单目标）；无窗 `NOT-APPLICABLE` |
| `buff-battle-voice` | 95 % | 141 的锚定区间 | **PASS / PASS / FAIL（96.1 / 95.0 / 89.8 %）** |
| `key-buffs-beyond-141` | 95 % | 世界建模的其它自身状态 | FAIL（三副本 75.4 / 69.9 / 67.1 %，逐状态见下） |
| `critical-mapping` | 100 % | 直伤事件（按动作锚点配对） | FAIL（94.8 / 89.1 / 77.0 %，逐动作见下） |
| `time-offset-policy` | — | — | `NOT-APPLICABLE`（无 calibration 偏移） |

`key-buffs-beyond-141` 的逐状态读数（m1s，`--set=reference-101`）：`125 94/100`、`128 100/100`、`2692 91/165`、
`2964 94/100`、`3861 539/946`、`3862 100/100`、`3863 97/100`，三首歌 `2216 16/25`、`2217 12/21`、`2218 14/21`。
它从 `UNTESTED` 变成实测是 R1.4 的实质进展：**日志里一直有这些状态的 `applybuff` / `removebuff` 事件**，
此前读不到只是因为日志侧区间读取器的清单只列了 141 与三首歌（见下文"2026-10-30：读取器范围"）。
现在它是四条判据里最容易 FAIL 的一条，而那是真读数。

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
"等谁"，而 oGCD 天生不受 GCD 全锁。三条测试在 `test/AEAssist4.BardAI.Fidelity/DirectWorldReplayTests.cs`，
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

## 未测 / 不许抬 `deployable` 的项

- **量谱 / 诗心**：v2 日志没有 gauge 事件，需要真机 `WORLD` 探针（`docs/world-probe.md`）；本轮**未测**。
- **DoT 窗口的剩余缺口（已修两半）**：`dot-windows-main-target` 从 73.7 / 86.0 / 74.2 % 涨到
  **84.4 / 91.3 / 74.2 %**（判据 95 %），仍未达标。两次修复各自 +5 点左右。
  修掉的第一半：负 delta 的窗口里绝大多数是**整段战斗后段没有世界跳**，不是零散错拍——20 份 parse 里
  18 份的 `maxWorld` 与 `maxLog` 相差不到 100 ms，另有 2 份的世界 DoT 跳**提前终止**
  （`fQrtxmF2LpcKJYPj-f4` 世界停在 381 745 ms、日志到 519 717 ms，差 138 s；
  `7BynagtfKYNpbc8D-f11` 停在 425 139 ms、日志到 506 136 ms，差 81 s）。
  机制在边界上：世界的 DoT 从**施加时刻**起算 `DotDurationMs = 45 000`，而日志里 DoT 的起边比产生它的
  `cast` 晚——新鲜 `applydebuff` 的实测滞后是 **1 241–1 332 ms**（262 对 7406/7407 样本，p50 = 1 292 ms，
  服务器结算节拍，与 `damage` 的 533–1955 ms 同类）；`refreshdebuff` 的滞后更短（失败样例里 623 ms）。
  两者合起来的效果是**世界总比日志早到期**：失败样例里世界 382 149 ms 到期、日志 382 759 ms 才移除，早 610 ms。
  `Iron Jaws` 的两条 DoT 带 `RefreshOnly: true`（官方词条是"已有的续、没有的不铺"，`SimulatedActionSpec.cs:247`），
  一旦那一发 3560 落在"世界已到期、日志还没到期"的那段缝里，它既不铺也不续——此后整个战斗的
  DoT 都没有了，而重放里没有人补（`Iron Jaws` 是唯一的续法）。实测该形态：`fQrtxmF2LpcKJYPj-f4` 的世界
  DoT 到期于 382 149 ms、日志 `removedebuff` 在 382 759 ms，而日志的 3560 落在 **382 359 ms**——
  正好在两者之间那 610 ms 的缝里。
  **修法**：`SimulatedCombatWorld` 记下"最近一次到期移除的状态 id / 目标 / 时刻"（`_expiredStatusIds`
  等三张表，`AdvanceStatuses` 里写），`ShouldApplyStatus` 的 `RefreshOnly` 分支在这条状态**刚刚到期**
  且距移除不超过 `RefreshOnlyGraceMs = 1_900` 时也判"挂着"。1900 ms 取自实测结算延迟的上界，且小于
  一个 GCD 的 2.5 s，所以同一发 GCD 的窗口里最多命中一次。
  **这不重开 `docs/ai-acr/negative-results.md` §29.5**：这一格只在"状态真的挂过并到期"时写，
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
  m2s 仍停在 74.2 % 且不归这条机制：它的 `world/log ticks` 已是 105.3 %（世界比日志多跳），
  51.2 % 的窗口算 off-target，归 `dot-all-targets`。
  测试 `B1aSemanticsTests.IronJawsStillRefreshesADotThatOnlyJustExpiredButNeverInventsOne` 两个方向都钉：
  宽限改成 0 ⇒ 红（续不上）；`RefreshOnly` 整个短路 ⇒ 红（凭空铺出来）。
  **剩下的缺口**：m2s 停在 74.2 %，而它的 `world/log ticks` 已经是 `105.3 %`（世界比日志**多**跳）——
  那是**多目标**口径（`coverage on-target 426/873`，51.2 % 的窗口被算成 off-target），归 `dot-all-targets`，
  不是这条单目标机制能修的。m1s 停在 91.3 % 的两种形状（`tickCountDelta` 两端各一撮：`−15..−7` 与 `+9..+14`）
  也查过并撤回了一种改法：27 份 parse 确实共享一段 Boss 离场（交集 `[68807, 113652]`，长 44 845 ms，
  全语料 19 265 条 DoT 跳落在其中 **0 条**，与 m2s 的 6.64 % 相反），但给它补全局 `untargetable` 段会让
  **cast recall 7349 → 6811（−538 发）** 而 dot 一分不涨（484/530 → 484/530）——那 44.8 秒里诗人打了
  8 346 发（占 7.05 %）在 add 上，全局段把 add 一起关掉了；要表达得用逐目标的 `SpawnMs` / `DespawnMs`。
  `m1s.json` 的 `segments: []` 因此不是漏填：`evidence` 的判据是"连续 GCD 空档"，而 Boss 离场期间没有空档
  （[negative-results.md](../ai-acr/negative-results.md) §22）。
- **多目标**：重放只锁主目标，副 boss / add 的 DoT 窗口被排除并按副本计量；B6 **不认证**多目标 DoT，归属 C1/C2 的轴与后续的目标化重放。R1.4 把它登记为 `dot-all-targets` 的 `UNTESTED`（有窗时）或 `NOT-APPLICABLE`（无窗时），不再只写在一句备注里。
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
3. 同一次改动里更新本文件、`config/fidelity-thresholds.json`、[readings.md](../ai-acr/readings.md) 的 B6 表与计划 B6 的状态行；只改表 = 不成立。
