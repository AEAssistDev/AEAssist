> 回答什么问题 / 读者 / 不回答什么：回答 B6 事件级保真度的**机读形状**——报告 schema、四个口径的精确定义、阈值文件与重定规则、首轮重定的读数与残差归因；读者是改保真度测量、重定阈值、判断「世界能不能拿来训练」的人。不回答世界怎么跑（见 [combat-simulation-dynamics](../../openspec/specs/combat-simulation-dynamics/spec.md) 与 `test/AEAssist4.Simulation/`）、不回答 KPI 口径（见 [brd-kpi-v1.md](brd-kpi-v1.md)）、不回答读数的叙述版（见 [ai-acr/readings.md](../ai-acr/readings.md)）、不回答负结果（见 [ai-acr/negative-results.md](../ai-acr/negative-results.md) §13）。

# B6 事件级保真度契约（v2）

> 状态：**schema `brd-fidelity-v2` 已实装**（2026-10-26）。阈值完成**首轮重定**：初值 99 % / 95 % / 95 % 是预设，第一次 20 份 × 3 副本采集后按实测重定（见「首轮重定」）。重定不改变「B6 是硬闸」的语义，只改变门槛落点；残差逐条归因，不许只改表。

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
| cast 未匹配 | lindwurm 894 / m1s 1 027 / m2s 1 473 | 拒绝集中在 `7409`（前提 3861/128 或 3666 不在场）、`36975`、`3558`、`16495`「当前不就绪」；有一类是 Battle Voice 在动画锁内被拒（>500 ms，队列吃不下） | 世界时序 / 重放单目标假设 |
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

## 未测 / 不许抬 `deployable` 的项

- **量谱 / 诗心**：v2 日志没有 gauge 事件，需要真机 `WORLD` 探针（`docs/world-probe.md`）；本轮**未测**。
- **多目标**：重放只锁主目标，副 boss / add 的 DoT 窗口被排除并按副本计量；B6 **不认证**多目标 DoT，归属 C1/C2 的轴与后续的目标化重放。
- **damage**：不判门（口径待定）。
- **队友 buff 相位**：属于环境（C3），不是本闸的口径。

## 重定流程（下一次）

1. 先修测量臂或世界，再重跑 `--report-only` 两遍（逐字节相同）。
2. 用同一规则重算阈值；只许在**残差已归因**的口径上重定，不许把未归因的残差算成新常态。
3. 同一次改动里更新本文件、`config/fidelity-thresholds.json`、[readings.md](../ai-acr/readings.md) 的 B6 表与计划 B6 的状态行；只改表 = 不成立。
