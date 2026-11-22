# 技术设计：恢复期的摆位判据

## 1 死亡语义

| 项 | 死亡时 | 复活后 |
|---|---|---|
| buff（歌、猛者、战歌、终章、药） | 全部清空 | 按复唱重新上 |
| 量谱资源（灵魂之声、诗心、尾声） | 归零（`BardDeathSnapshot` 记的就是这些） | 歌重新唱才回来 |
| 目标身上的 DoT | 不删，继续跳 | 可能已到期（死亡期 8–25 秒） |
| 复唱（歌 120 秒、猛者/战歌/终章、心碎充能） | 继续走 | 不因死亡缩短或延长 |
| GCD 相位、爆发锚点 | 被打断（`_cycleAnchorMs` 是跨帧状态） | 没有自动重锚 |

一句话：死亡清空的是「能唱什么、能交什么」的资格，不是「还要等多久」。

## 2 现有实现与三个缺口

`Runtime/BardRecoveryController.cs:10-20` 的四件事：两条边沿（IsDead）、死前最后一帧的爆发相位分类（`BardDeathSnapshot`）、复活后「按循环里的下一首」推进、补焦点缺的 DoT。两条硬门在 `:63-68`。

| 缺口 | 现状 | 后果 |
|---|---|---|
| 重锚 | `_cycleAnchorMs` 只在「当前歌 == 轴首曲」时重置（`BardScheduler.cs:133-138`） | 死后 WM 挪走，爆发轴相对 `5 + 120k` 永久漂移 |
| 歌复唱网格 | `NextSongInCycle` / `RecoverySongShouldWait` 只看循环下一首 | 三首都在复唱时说「等一下」，不把空档期拿去摆位 |
| 静态阈值 | 10 秒 DoT 门、5 秒保持门 | 与「剩余窗口能叠多久」「episode 还剩多久」无关 |

## 3 可唱集合与空档

对复活时刻 `r`：

```
ready(s)  = lastCast(s) + 120s            # 各自复唱，s ∈ {WM, MB, AP}
legal(r)  = { s : ready(s) <= r }         # 空集时必然出现无歌期
```

三首歌的复唱都从各自的施放算起，与死亡无关。空档 `hole = [首段结束, 下一首 ready)` 是**待摆位置**，不是「恢复慢」：它只决定放在团辅窗之前还是之后。

## 4 重锚

```
W          = 下一个团辅窗头（5 + 120k ≥ r）
wmTarget   = W + k·120
wm         = max(wmTarget, ready(WM))
wmAlignErr = wm − wmTarget
```

- `|wmAlignErr| ≤ 1 GCD` → 对齐这一窗（把 WM 落在 `W ± 1 GCD`）；
- 否则保 WM 复唱节奏、放弃这一窗对齐。理由：硬塞会让整条轴错位 40 秒以上（见 §8 的例子）。

`W` 由 `BardObservation.PartyBuffPhase` 的 120 秒网格给出，不需要真实队友数据。

## 5 终章

终章倍率 `1 + 2% × Coda`（`BardDamageModifiers.cs:58`），1/2/3 层 = 1.02 / 1.04 / 1.06；Encore 档位 700 / 800 / 1100（`BardPotencyScalings.cs:102-111`）。复活后凑 3 层要三首歌 ≈120 秒，所以下一窗的终章大概率 1–2 层。

判据：`overlap(now, W) × m(coda) − overlap(now, W+120) × m(coda')` 与「把终章复唱推到下一窗」的代价比。终章是 oGCD、零 GCD 成本，所以它永远只是「这一窗交 / 不交」，不挤占任何 GCD。

## 6 爆发补交阈值

三个采样点决定全部行为：

| 采样 | 情境 | 判据 |
|---|---|---|
| 窗口内复活 | 剩 15 秒 | 猛者 oGCD、零成本、重叠 15 秒，且 120 秒复唱让下一发落在下一窗内 → 立刻交 |
| 窗口前约 10 秒复活 | 118 秒、窗 125 | 现在交重叠 13 秒 vs 留到 125 重叠 20 秒；episode 175 秒结束两者都只用一次 → 留 |
| 刚开完爆发就死 | `BurstJustOpened` | 保持到下一窗是对的**只有当** episode 足够长、这一发本来用不完两次；否则应立刻补交 |

结论与实现等价的说法：`BurstJustOpened` 的 5 秒保持门保留，保持的终点不是「事件预算」这个抽象量，而是 `_burstReleaseAtMs = (窗口起点 ?? deathAtMs) + BurstCycleMs`（`BardRecoveryController.EnterDeath/TrackBurstOverlap` 写死这一条）；「这一发本来用不完两次」的那一半由 `BardRecoveryBurstHold.ShouldHold` 的 `untilNextMs <= recoveryBudgetMs` 承担——下一窗落在 120 秒恢复预算内才按住，否则按「立刻补交」处理。两者合起来就是原设计里的 `min(窗起点 + 120 秒, 事件预算结束)`，只是把「事件预算」落在恢复预算这个常数上，不再从 episode 长度另算一个量。

## 7 DoT 优先级

死亡不删 DoT，但 8–25 秒死亡期会让它到期。歌的复利（诗心 → 灵魂之声 → 绝峰箭、Muse → GCD）通常高于一条 DoT，所以：

```
补 DoT 条件 = 剩余 ≤ 3 秒 或已断，且 当前没有更值钱的恢复项（歌 / 爆发补交）
```

`RecoveryDotGuardMs` 从「10 秒内不重上」降成「不重上仍有 ≥3 秒的那条」，其余交给 `BardExpectedGain` 的 `IJ` 账（`Decision/BardExpectedGain.cs:47-66,153-176`）。

## 8 恢复规划器

```
solve(r, lastCast, W, episodeEnd):
  legal = { s : lastCast[s] + 120s <= r }
  if W - r <= 45s:
      if WM ∈ legal:  first = WM;  wmAt = r;  burst = true
      else:           first = argmin_s∈legal |ready(WM) − W| 的桥接歌
                      wmAt  = max(ready(WM), W) （若 |差| ≤ 1 GCD 就对 W）
  else:
      first = argmax_s∈legal bridge(s) → W          # 空档优先分支
  burstNow = overlapGain(r, W) > shiftedRecastLoss(r)
  dotOrder = 按剩余跳数升序，且排在恢复项之后
  return (first, wmAt, burstNow, dotOrder)
```

例（复现「歌复唱网格最坏」）：放浪神 0.85、贤者 44.10 落地（军神从未唱过）；47 秒死、55 秒复活 → `legal = {军神}`（复唱就绪），军神 55→89；`ready(WM)=120.85`、`W=125` → `|120.85−125|=4.15 秒 > 1 GCD`，所以保复唱节奏、WM 落在 120.85，空档 89→120.85（31.85 秒）只能接受，并把它记成 `songHoleMs`。

## 9 矩阵与读数

现有矩阵（`DeathRecoveryMatrix.cs:40-43,:60-61`，3 boss × 8 时刻 × 1/2 目标 = 48 格）只验「恢复完成 / 不重开爆发 / 恰好一死一复」（`DeathRecoveryReport.cs:43-47`）。扩展：

| 维度 | 值 |
|---|---|
| 死亡时刻 | 6 / 15 / 25 / 47 / 55 / 95 / 115 / 125 / 135 秒 |
| 死亡时长 | 8 / 15 / 25 秒 |
| episode 长度 | 120 / 175 / 300 秒 |
| 配对 | 每格跑一次无死亡孪生 |
| 读数 | `songHoleMs`、`wmAlignErrMs`、`codaAtRf`、`burstOverlapS`、`dotDowntimeMs`、`lossVsTwin` |

跳过规则沿用 `DeathRecoveryMatrix.cs:73-88`（boss 总长装不下恢复预算则 skipped）；退出码沿用 `:110-115`。新增列只追加，不改旧列，保证 48 / 46 / 2 / 0 的旧读数可对照。

### 9.1 第二阶段实现记录（2026-11-22）

- **可选矩阵**：`--matrix=default|extended`（`DeathRecoveryAxes.cs`）。扩展的 **第四个长度取 390 秒**：它是 lindwurm 的声明总长（正是 `trace --schedule=free` 的硬门轴），并且落在 m1s（515 900 ms）与 m2s（573 300 ms）的总长之内，所以三个 boss 都能真跑到 390 秒；其余三档 120/175/300 保持本表原值。每个 boss 只用自己那一条声明响应轴（`test/AEAssist4.Simulation/Schedules/responses/{boss}.json`），不派生第二套。
- **规模与记账**：648 planned = 384 run + 264 skipped + 0 failed。120 秒档整档跳过（装下至少要 128 秒），175 秒档只剩 6/15/25 秒三档时刻；`skipped` 只出现在「episode 长度装不下恢复预算」这一条。
- **孪生缓存**：`DeathRecoveryTwinCache` 的键是 `(boss, targets, episodeMs, luckProfile)`，不含死亡时刻（孪生本身没有死亡）；一次孪生跑完把该轴所有 watch window 的 baseline 一起取回，每格取自己那 30 秒的一片。全部格子都没显式指定 `ProcScript`，所以 `luckProfile` 恒为 `default`（多运气轴的插槽已留好）。扩展矩阵只跑 18 个孪生轴。
- **`codaAtRf` 与 `codaCast` 分开记**：判据在「RF 第一次可交」那一帧读层数（`codaAtRf`），按住放开时记落地层数（`codaCast`）。三档分布读 `codaCast`：扩展矩阵 1/2/3 层 = 4 / 56 / 36 格（判决层数全部是 1 层）。
- **T1 精化**：`Solve` 多两个入参（当前歌 + 剩余），并在 `gap > 0` 时给出 `StartDelayMs` 摆位；`death-song` 的 `songLapse` 21 000 → 600 ms，同一场 `weaveDenied` 0 → 5（GCD 车道空转），`floors` 仍 FAIL。

## 10 训练侧

- 死亡场景进 `startState`/`phase` 族，被动注入，**不新增搜索维度**。
- 目标函数在死亡族上用 `lossVsTwin = twin_objective − episode_objective`，不用绝对 potency。
- regret ledger（[bard-strategy-discovery](../2026-11-22-bard-strategy-discovery/design.md) §5）在死亡族上直接给出「该补交还是该留」「先唱哪首」的 regret，结论写成 gate 条件或恢复判据，不写进基因组。
- 三个关键采样点（窗口内 / 窗口前 10 秒 / 贤者刚落地）必须各自有格，不允许用平均值代表。

## 11 诊断与门的分界

- `death-recovery` 仍是**诊断**（`recovery.md`「只作诊断」），不进发布门。
- 新增读数只进 report 与 `lossVsTwin`；唯一允许收紧的是 `songHoleMs`——当某格的空档期可以避免却没有避免时，报为「可避免缺口」，不报失败。
- `RecoveryBudgetMs=120_000` 的语义不变：它只是计数窗口。

## 12 风险

1. `lastCast` 在跨地图/重进战斗时可能失真 → 只信 `BardSessionMemory` 的施放记录，缺失时按「复唱就绪」处理并记一条诊断。
2. 同图多目标时 `W` 与 `r` 的相对关系会变 → 先只对单目标矩阵，多目标另开格。
3. 孪生 episode 的成本翻倍 → 孪生只跑一次并缓存，读数按 (场景, 时刻) 复用。
4. 重锚后可能把爆发推得比「保持门」更远 → 用 §6 的事件预算把两者合成一个判据，避免两条规则互撞。

