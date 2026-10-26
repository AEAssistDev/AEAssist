> 回答什么问题 / 读者 / 不回答什么：回答 D1 决策点数据集与 D2 分层一致率/后悔分桶的**机读形状**——schema、决策点与例外的精确定义、重放滞后的口径、一致率与后悔的定义、确定性与门；读者是拿这份数据集做 D3/D4/D5、或改这套导出的人。不回答世界怎么跑（见 `test/AEAssist4.Simulation/`）、不回答保真度阈值（见 [brd-fidelity-v1.md](brd-fidelity-v1.md)）、不回答读数叙述版（见 [ai-acr/readings.md](../ai-acr/readings.md)）、不回答负结果（见 [ai-acr/negative-results.md](../ai-acr/negative-results.md)）。

# D1 决策点数据集契约（`brd-decisions-v1`）

> 状态：**已实装**（2026-10-26）。三份参考集（`reference` / `reference-101` / `reference-102` = `lindwurm` / `m1s` / `m2s`，各 20 份 parse）全部导出，`partition` 与 `world` 两条完整性门在 60 份 parse 上通过；`--verify` 在同一份输入上重放两次，JSONL 逐字节相同。

## 命令

```powershell
dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll eval decisions `
  --sets=reference,reference-101,reference-102 --generated-on=2026-10-26 `
  [--in=artifacts/fflogs] [--out=artifacts/reports/decisions] [--limit=N] `
  [--step-ms=100] [--workers=N] [--weights=path] [--verify] [--regret=N]
```

- `--sets` 的每个集按 `BardThresholdsCalculator.DefaultFightMap` 映射到一个副本（与 `eval kpi-thresholds` 同一张表），同时也是 `Schedules/<fight>.json` 的 boss 轴 id。
- `--in` 是参考数据根（读 `<in>/<set>/reference-sequences.jsonl`）；`--out` 是产物目录（写 `<fight>.jsonl` + `summary.json`）。
- `--generated-on` 必填，只原样落盘，**不读墙钟**；同一条命令两跑逐字节相同。
- `--verify`：同一份输入在**同一进程里**重放两次，比对整份 JSONL 与 10 个等距抽样的决策点；结果写进 `summary.json` 的 `fights[].verification`。
- `--regret=N`：D2 的后悔评估，每条 parse 最多评 N 个不一致决策点（等距抽样）。给 0 / 不给 = 不算后悔（`regret` 段仍写口径，`fights` 为空）。
- 退出码：0 = 完整性门与（开了 `--verify` 时的）确定性门都过；1 = 门不过（划分不完整 / 世界接受数与决策点对不上 / 两跑不一致）；2 = 参数或数据文件错误。

## 产物

| 文件 | schema | 内容 |
|---|---|---|
| `artifacts/reports/decisions/<fight>.jsonl` | `brd-decisions-v1` | 一行一个**决策点**，按 `(parse 序号, 决策序号)` 升序 |
| `artifacts/reports/decisions/summary.json` | `brd-decisions-v1` | 逐副本 / 逐 parse 的计数、例外、滞后、一致率、分层一致率与后悔分桶 |

## 决策点 = 什么

一套参考 parse 被**原样重放**进模拟世界：`FidelityRotationHost` 按记录时刻把日志里的施法交给生产调度器（B6 的强制时刻重放，**不另写一套世界驱动**），同一次回调里再让**影子策略**看一眼同一帧。影子策略是生产 `BardPolicy`（同基因组、同轴时间轴、**没有起手 plan**），在重放帧上按生产的调用节奏被问（GCD lane 与 oGCD lane 各自一次），只抄纯值：不提交、不改世界、不改重放决策。

**决策点** = 一个满足全部条件的重放帧：

1. 世界这一帧真的能交 GCD：GCD 复唱归零、不在动画锁里（调度器的 GCD lane 在复唱剩 ≤ 500 ms 时就会开放，那只是真机的排队窗口；模拟世界拒绝提前提交）；
2. 日志里有一发 GCD 施法到点（`FidelityRotationHost` 的队头被消费）；
3. 帧可决策：玩家活着、有当前目标且可选中、不落在宿主的"停手"窗（锁行动 / 死亡）里。

条件 1 与 2 同时成立才问重放 host，因此**日志里早到的那一拍不会被消费掉**（B6 的 500 ms 队列接受就是为这件事存在的）。条件 3 不成立时这一发记**例外**，不是决策点。

**可决策的 GCD 周期** = 日志里映射得到、且世界技能表能执行的一发 GCD 施法，它落在可决策帧上。每一发这样的施法**恰好**是一条决策点或一条例外（划分完整性，`partitionOk`）。世界最终接受的发数必须等于 `humanApplied = true` 的决策点数（第三方对账，`worldAgrees`）。

## 一行 JSONL

固定键序，`JsonNode` 直接输出（无缩进、单行、末尾 `\n`）。

| 字段 | 含义 |
|---|---|
| `schema` | 固定 `brd-decisions-v1` |
| `set` / `fight` | 参考集 / 副本 id |
| `p` / `rank` / `report` / `fid` | parse 序号（副本内 rank 升序，0 起）/ 榜名次 / FFLogs report code / fight id |
| `i` | 决策序号（该 parse 内 0 起，按 `t` 升序） |
| `t` | **决策帧**时刻（`CombatFrameHeader.SampledAtMs`） |
| `logT` | 那一发日志 GCD 的记录时刻（相对战斗开始） |
| `lagMs` | `t − logT`（见「重放滞后」） |
| `window` | 决策帧上的轴窗口：`none` / `untargetable` / `invulnerable` / `action-locked` / `dead`（多个标志同时成立时按 `ToLowerInvariant` 拼接） |
| `state` | 策略看到的那一帧（`BardState` 投影，见下） |
| `cands` | 策略自己的 **ready GCD 候选面**：`[{a: 动作键, s: 分数}]`，分数降序、平手按动作序号升序；与 `eval ceiling` 的候选面同源（`BardPolicy.CopyGcdCandidates`），上限 20 |
| `chosen` / `chosenScore` | 策略**这一帧会交**的那一发（`null` = hold）与它的分数 |
| `argmax` / `argmaxScore` | 候选第一名（hold 时也有；与 `chosen` 只在"策略选择不出手"时不同） |
| `human` / `humanId` / `humanRank` | 日志那一发映射到的 catalog 动作键 / 游戏动作 id / 它在 `cands` 里的名次（不在候选面里 = `null`） |
| `humanInCands` | 人那一发在不在策略候选面里（D2 的 Q(human) 只在 `true` 时有定义） |
| `humanApplied` | 世界有没有真的接受人那一发。`false` = **帧可决策、动作不可执行**（proc / 充能 / 前提），状态与我们的选择照常记录 |
| `humanRejection` | `humanApplied = false` 时世界给的回执原文（失败原因由世界给，不由本工具猜） |
| `agree` | `chosen == human`（`chosen` 为 `null` 时 `false`） |

`state` 的字段（固定键序）：`elapsed` / `timelineElapsed`、`song` / `songRemaining`、`repertoire` / `soulVoice` / `coda`、`caustic` / `storm`（主目标两条 DoT 剩余）、`raging` / `battleVoice` / `radiantFinale` / `radiantStacks`、`hawksEye` / `barrage` / `blast` / `resonant` / `encore` / `encoreStacks`、`hostileCount` / `threat` / `playerHp` / `partyMinHp`、`gcdRemaining` / `weaveCapacity` / `inCombat`、`partyBuff` / `nextPartyBuff`、`causticSnapshot` / `stormSnapshot` / `potion` / `dead`、`focusCount`、`target`（`id` / `objectId` / `dataId` / `role` / `valid` / `present` / `targetable` / `attackable` / `blacklisted` / `hpPercent` / `lifeMs` / `targetableRemaining` / `caustic` / `storm` / `distance`）。

状态来自**第二份观测层**（`BardObservation.Refresh` + 策略自己的 DoT 快照倍率），与 `eval kpi` 的 `--kpi` 采样同一套做法：策略自己那份观测只在它的 lane 打开时刷新，但两条 lane 的刷新都以帧时刻为门，所以在决策帧上两份读数一致。

## 例外类

| 类 | 含义 |
|---|---|
| `no-target` | 提交帧上没有当前目标 |
| `untargetable` | 目标存在但不可选中（轴的 untargetable 窗，或世界回执说不可选中） |
| `dead` | 玩家死亡（轴的 `PlayerDead` 窗，或帧上的 `IsDead`） |
| `stop` | 轴的停手窗（`ActionLocked`），或世界回执说被锁行动 |
| `gcd-not-ready` | 到了提交帧世界仍没就绪（复唱 / 动作可用性）——本实现的门让这类基本为 0 |
| `blacklisted` | 目标在 DoT 黑名单里（轴数据） |
| `unmapped` | 日志那一发在世界的技能表里不存在（映射不上），根本没法决策 |
| `unsubmitted` | 落在重放视界之外（parse 最后几帧没跑到） |
| `rejected` | 世界拒绝且上面哪一条都不成立——单列并带原因，不猜 |

前四类就是计划 D1 写的那四类；后五类是这套重放真正会遇到的其它情况，**单列**、绝不折进前四类。`precondition` 不在表里：人那一发因为 proc / 充能 / 前提不足被世界拒掉时，帧仍然可决策，那一发记成 `humanApplied = false` 的**决策点**而不是例外。

## 重放滞后（`lagMs`）

`t − logT`。世界只有**一份**复唱（这条 parse 的 GCD 间隔中位数，与 B6 同一个口径），所以：

- 一个帧（100 ms）以内是正常：日志那一发在下一个 100 ms 帧上被重放。
- 更大意味着世界的固定复唱**装不下**这段日志的节奏（军神 / 诗心把 GCD 压短的段落），重放队列因此积压。此时记录的状态是**出帧那一帧**的状态，可能已经包含人类"之后"的 oGCD 效果。

**状态敏感**的用途（拟合价值、行为克隆）请按 `lagMs` 过滤；`summary.json` 逐 parse 给出 `p50 / p90 / max` 与 `> 100 ms` / `> 500 ms` 的计数，不许把滞后当成 0。`fights[].lagMs` 的 `p50MedianOfParses` / `p90WorstParse` 是**逐 parse 值的汇总**（中位 p50、最差 parse 的 p90），**不是**全体决策点的 pooled 分位；pooled 值请从 JSONL 的 `lagMs` 直接算（2026-10-26 三场 pooled p50 67 ms / p90 153 ms / p99 2.4 s / max 5.4 s）。

## `summary.json`

| 段 | 内容 |
|---|---|
| `schema` / `generatedOn` / `command` / `policy` / `stepMs` / `evaluationsPerStep` / `candidateCap` | 判定上下文（`policy` 写明"生产策略 + 无起手 plan + 影子观察"） |
| `definitions` | 逐字写死 `decisionPoint` / `decidableGcdCycle` / `exceptionClasses` / `state` / `candidates` / `chosen` / `humanApplied` / `agreement` / `lag` / `policyRuns` 的口径（下游读这段，不读注释） |
| `summary` | 全仓合计：`parses` / `decisions` / `appliedDecisions` / `unappliedDecisions` / `executableGcdCasts` / `logGcdCasts` / `worldAcceptedGcds` / `exceptions{}` / `partitionOk` / `worldAgrees` / `agreement` / `matches` / `lagBeyondOneFrame` / `lagBeyondHalfSecond` |
| `agreementStrata` | `burst` / `targets` / `stopWindow` / `death` / `declaredBurstWindow`，每个维度 `{definition, buckets[{bucket,n,matches,agreement,measured}]}` |
| `regret` | 见下 |
| `fights[]` | 逐副本：同样计数 + `exceptions{<class>: {n, samples[]}}` + `lagMs{p50MedianOfParses,p90WorstParse,max,beyondOneFrame,beyondHalfSecond}` + `verification{rerun, byteIdentical, sampleFrames, sampleIdentical}` |
| `parses[]` | 逐 parse：`rank` / `report` / `fightId` / `player` / `durationMs` / `gcdDurationMs` / `decisions` / `appliedDecisions` / `matches` / `agreement` / `humanInCandidates` / `executableGcdCasts` / `unexecutableGcdCasts` / `unsubmittedGcdCasts` / `worldAcceptedGcds` / `worldGcdSubmissions` / `partitionOk` / `worldAgrees` / `lagMs{p50,p90,max,beyondOneFrame,beyondHalfSecond}` / `exceptions{}` |
| `integrityOk` / `verifyOk` | 两条门的结果（`verifyOk` 在没开 `--verify` 时是 `null`） |

## 一致率

`agreement = matches / appliedDecisions`，其中 `matches` = `chosen == human`，分母只算 `humanApplied = true` 的决策点（人那一发在世界里不可执行的那些不进分母，单列在 `unappliedDecisions`）。

**它不是目标函数**（LCS 教训，计划 §2）。它只回答"在人类自己的状态上，我们的第一选择是不是他们那一发"。旧 `intent-match` 的读数是**意图**层面的（四类）且在独立的策略轨迹上算，与本口径不可直接比；口径不同就并列写、不换算。

## 分层（D2）

| 维度 | 桶 | 口径 |
|---|---|---|
| `burst` | `in` / `out` | **状态**里猛者 / 战斗之声 / 光明神任一剩余 > 0 = 窗内。三根参考轴的 `Timeline.BurstWindows` 都是空的（轴没声明爆发时段），所以这一层按策略看到的 buff 事实切 |
| `declaredBurstWindow` | `in` / `out` | 轴声明的 `BurstWindows`。三根轴都为空，因此这一层全 `out`；等轴声明了爆发时段才有信息量 |
| `targets` | `single` / `double` | `hostileCount >= 2` 或 `focusTargetCount >= 2` = 双目标 |
| `stopWindow` | `in` / `pre` / `post` / `none` | 停手窗 = 轴的不可选中 / 锁行动 / 死亡段。`pre` = 起点前 10 秒，`post` = 终点后 10 秒，`in` = 窗内 |
| `death` | `after-death` | 决策帧晚于该 parse 的第一次死亡。**`post-resurrection` 不在本数据里**：参考序列只带死亡时刻、不带复活时刻；三份参考集的 60 份 parse 全部零死亡，所以这两个桶都是"没有样本"，不是"算出来是 0" |

## 后悔（D2）

对不一致的决策点（`chosen != human`），在**同一个重放状态**上分别评估 `Q(human)` 与 `Q(ours)`：

```
前缀 = 日志重放到决策帧（含人类的 oGCD）
续跑 = 生产策略从决策帧一路跑到 parse 结束，第一发 GCD 用 ForcedDecisionPlan 钉成要评估的动作
Q     = 收场 ExpectedDamage + PartyBuffDamage（与 eval ceiling 同一个目标）
regret = Q(human) − Q(ours)        // 正 = 我们那一发更差
```

同一根 D1 host 上加一个 `switchAtMs` 就够，不需要世界 fork。续跑策略是**新的**生产策略实例，并用 `ResumeAt(决策帧的 ElapsedMs, 决策帧)` 把战斗时刻锚回去（否则"开场 10 秒"那条门会在战斗中途重新成立）。

**只评可评的**：三个条件都成立才算候选——`humanApplied`（世界接受过人类那一发）、`humanInCands`（那一发在策略候选面里）、`lagMs <= 500`（状态可信）。不成立的逐类计数（`excluded.notApplied` / `notInCandidates` / `tooLate`）。强制没落地（`ForcedApplied != 1`）或掉出候选面（`ForcedMisses > 0`）→ `notEvaluable`，带原因，**不补 0**。

抽样是**确定性**的：每条 parse 对合格决策点等距取最多 `--regret=N` 个（顺序 = 决策序号）。`summary.regret.sampling` 写明这条规则，`candidates` / `selected` / `evaluated` / `notEvaluable` 逐副本给出。

分桶四个：`byOurAction` / `byHumanAction`（按动作键）、`byOurClass` / `byHumanClass`（按动作类：`dot` / `song` / `burst` / `proc` / `filler` / `hold`，由 `BardActionTag` 判）。两侧的值是**同一个** `regret`，只是分组维度不同：按我们的动作分组回答"我们多打的那一发值不值"，按人类的动作分组回答"我们没打人那一发亏不亏"；正 = 人那一发更好。`topSkills` 是全仓按 `Σregret` 排的前三（我们侧），带 `n`。

## 确定性

- 不读墙钟、不用 `System.Random`；时间只来自帧头与 parse 数据。
- 输出按 `(parse rank, 决策序号)` 与固定键序装配；`--generated-on` 只原样落盘。
- 同一条命令两跑：JSONL 逐字节相同（`--verify` 在进程内验证整份文本 + 10 帧抽样；跨进程用 SHA-256 对比过三份文件）。
- 并行只发生在 parse 之间与决策之间，结果按序号装配，不影响字节。

## 不回答什么

- 不回答"人类为什么这么打"（本数据集只记他们打了什么、我们在同一状态上会打什么）。
- 不回答"哪个动作更强"（后悔只在**同一状态**上比两个动作，且只覆盖 `--regret=N` 的抽样）。
- 不回答保真度（世界能不能复现这份日志是 [brd-fidelity-v1.md](brd-fidelity-v1.md) 的事；这里只把重放装不下的周期逐类列出来）。
- 不提供"人类选择"在 `humanApplied = false` 时的反事实（那一发在这个世界里不存在）。
